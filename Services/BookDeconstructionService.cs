using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NovelAgent.Models;

namespace NovelAgent.Services;

/// <summary>一次拆书请求：可组合当前作品章节、粘贴的参考文本、参考书名与拆书重点。</summary>
public sealed class DeconstructionRequest
{
    public List<int> ChapterNumbers { get; set; } = new();
    public string ReferenceTitle { get; set; } = "";
    public string ReferenceText { get; set; } = "";
    public string Focus { get; set; } = "";
}

/// <summary>拆书结果。</summary>
public sealed class DeconstructionResult
{
    public bool Success { get; set; }
    public bool Canceled { get; set; }
    public string Error { get; set; } = "";
    public string Report { get; set; } = "";
    public int SampleChars { get; set; }
    public int ReferenceChars { get; set; }
    public List<int> UsedChapters { get; set; } = new();
    public DeconstructionSummary? Summary { get; set; }
}

/// <summary>
/// 拆书服务：读取当前作品章节和/或作者粘贴的参考文本，调用模型生成结构化《拆书报告》，
/// 写入作品 deconstruction.md 并保存拆书摘要；报告同时可在资料库与全库搜索中查看。
/// </summary>
public sealed class BookDeconstructionService
{
    const int MaxChapterSamples = 8;
    const int MaxCharsPerChapter = 3500;
    const int MaxReferenceChars = 12000;
    const int MaxReportChars = 8000;
    const int MinSampleChars = 120;

    readonly BookWorkspaceStore _store;
    readonly ChapterFileService _chapters;
    readonly LlmService _llm;

    public BookDeconstructionService(BookWorkspaceStore store, ChapterFileService chapters, LlmService llm)
    {
        _store = store;
        _chapters = chapters;
        _llm = llm;
    }

    public async Task<DeconstructionResult> DeconstructAsync(
        string bookId,
        DeconstructionRequest request,
        Action<string>? onDelta = null,
        CancellationToken ct = default)
    {
        var result = new DeconstructionResult();
        if (string.IsNullOrWhiteSpace(bookId))
        {
            result.Error = "请先选择或创建一部作品。";
            return result;
        }
        var book = _store.LoadBook(bookId);
        if (book is null)
        {
            result.Error = "作品不存在。";
            return result;
        }
        request ??= new DeconstructionRequest();

        var samples = new StringBuilder();
        int sampleChars = 0;
        var usedChapters = new List<int>();
        foreach (int number in (request.ChapterNumbers ?? new List<int>()).Distinct().OrderBy(n => n))
        {
            if (usedChapters.Count >= MaxChapterSamples) break;
            var chapter = _chapters.ReadChapter(bookId, number);
            if (chapter is null) continue;
            string content = (chapter.Content ?? "").Trim();
            if (content.Length == 0) continue;
            string excerpt = content.Length > MaxCharsPerChapter
                ? content.Substring(0, MaxCharsPerChapter) + "\n…（节选）"
                : content;
            samples.AppendLine($"### 章节样本：第 {number} 章《{chapter.Title}》");
            samples.AppendLine(excerpt);
            samples.AppendLine();
            usedChapters.Add(number);
            sampleChars += excerpt.Length;
        }

        string referenceText = (request.ReferenceText ?? "").Trim();
        if (referenceText.Length > MaxReferenceChars)
            referenceText = referenceText.Substring(0, MaxReferenceChars) + "\n…（节选）";
        int referenceChars = referenceText.Length;
        if (referenceChars > 0)
        {
            samples.AppendLine("### 参考作品文本（作者提供）");
            samples.AppendLine(referenceText);
            samples.AppendLine();
        }

        result.UsedChapters = usedChapters;
        result.SampleChars = sampleChars;
        result.ReferenceChars = referenceChars;
        if (sampleChars + referenceChars < MinSampleChars)
        {
            result.Error = $"待拆解内容太少：请选择至少一章有正文的章节，或粘贴 {MinSampleChars} 字以上的参考文本。";
            return result;
        }

        string referenceTitle = (request.ReferenceTitle ?? "").Trim();
        string focus = (request.Focus ?? "").Trim();
        var genre = GenreLibrary.Get(book.Genre);
        string systemPrompt = PromptTemplates.DeconstructSystemPrompt(book, genre, referenceTitle, focus);
        string userPrompt = PromptTemplates.DeconstructUserPrompt(samples.ToString());

        string raw;
        try
        {
            raw = await _llm.CompleteAsync(
                systemPrompt,
                userPrompt,
                temperature: 0.3,
                maxTokens: null,
                mockHint: "deconstruct",
                ct: ct,
                onDelta: onDelta).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            result.Canceled = true;
            return result;
        }
        catch (Exception ex)
        {
            result.Error = ex.Message;
            return result;
        }
        if (ct.IsCancellationRequested)
        {
            result.Canceled = true;
            return result;
        }

        string report = NormalizeReport(raw);
        if (report.Length < 60)
        {
            result.Error = "模型未返回有效的拆书报告，请重试或补充更多文本。";
            return result;
        }

        _store.SaveDeconstruction(bookId, report);
        var summary = new DeconstructionSummary
        {
            DeconstructedAt = JsonUtil.Now(),
            ReferenceTitle = referenceTitle,
            SourceChapters = usedChapters,
            SampleChars = sampleChars,
            ReferenceChars = referenceChars,
            Focus = focus,
            Headline = ExtractHeadline(report),
            Model = _llm.Config.Model,
        };
        _store.SaveDeconstructionSummary(bookId, summary);

        result.Success = true;
        result.Report = report;
        result.Summary = summary;
        return result;
    }

    static string NormalizeReport(string? raw)
    {
        string text = (raw ?? "").Trim();
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            int firstNl = text.IndexOf('\n');
            if (firstNl >= 0) text = text.Substring(firstNl + 1).TrimEnd();
            if (text.EndsWith("```", StringComparison.Ordinal))
                text = text.Substring(0, text.Length - 3).TrimEnd();
        }
        if (text.Length > MaxReportChars) text = text.Substring(0, MaxReportChars).TrimEnd();
        if (text.Length == 0) return "";
        int firstLineEnd = text.IndexOf('\n');
        string firstLine = (firstLineEnd < 0 ? text : text.Substring(0, firstLineEnd)).Trim();
        if (!firstLine.StartsWith("#", StringComparison.Ordinal) || !firstLine.Contains("拆书", StringComparison.Ordinal))
            text = "# 拆书报告\n\n" + text;
        return text.Trim();
    }

    static string ExtractHeadline(string report)
    {
        var lines = report.Replace("\r\n", "\n").Split('\n');
        foreach (var raw in lines)
        {
            string line = raw.Trim();
            if (line.StartsWith(">", StringComparison.Ordinal))
            {
                line = line.TrimStart('>', ' ', '\t');
                if (line.Length > 0) return line.Length > 90 ? line.Substring(0, 90) + "…" : line;
            }
        }
        foreach (var raw in lines)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
            line = line.TrimStart('-', '*', ' ', '\t');
            if (line.Length == 0) continue;
            return line.Length > 90 ? line.Substring(0, 90) + "…" : line;
        }
        return "拆书报告已生成";
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NovelAgent.Models;

namespace NovelAgent.Services;

/// <summary>一次文风训练请求：可组合取样章节、参考文本、作者方向与训练方式。</summary>
public sealed class StyleTrainingRequest
{
    public List<int> ChapterNumbers { get; set; } = new();
    public string ReferenceText { get; set; } = "";
    public string Directives { get; set; } = "";
    public bool MergeExisting { get; set; } = true;
}

/// <summary>文风训练结果。</summary>
public sealed class StyleTrainingResult
{
    public bool Success { get; set; }
    public bool Canceled { get; set; }
    public string Error { get; set; } = "";
    public string Guide { get; set; } = "";
    public int SampleChars { get; set; }
    public int ReferenceChars { get; set; }
    public List<int> UsedChapters { get; set; } = new();
    public StyleTrainingSummary? Summary { get; set; }
}

/// <summary>
/// 文风训练服务：读取样本章节 / 作者粘贴的参考片段，调用模型提炼可执行的文风指南，
/// 写入作品 style_guide.md 并保存训练摘要；写手、修订师与对话助手会自动使用该指南。
/// </summary>
public sealed class StyleTrainingService
{
    const int MaxChapterSamples = 5;
    const int MaxCharsPerChapter = 4000;
    const int MaxReferenceChars = 6000;
    const int MaxGuideChars = 6000;
    const int MinSampleChars = 80;

    readonly BookWorkspaceStore _store;
    readonly ChapterFileService _chapters;
    readonly LlmService _llm;

    public StyleTrainingService(BookWorkspaceStore store, ChapterFileService chapters, LlmService llm)
    {
        _store = store;
        _chapters = chapters;
        _llm = llm;
    }

    public async Task<StyleTrainingResult> TrainAsync(
        string bookId,
        StyleTrainingRequest request,
        Action<string>? onDelta = null,
        CancellationToken ct = default)
    {
        var result = new StyleTrainingResult();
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
        request ??= new StyleTrainingRequest();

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
            samples.AppendLine($"### 样本章节：第 {number} 章《{chapter.Title}》");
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
            samples.AppendLine("### 参考文风片段（作者提供）");
            samples.AppendLine(referenceText);
            samples.AppendLine();
        }

        result.UsedChapters = usedChapters;
        result.SampleChars = sampleChars;
        result.ReferenceChars = referenceChars;
        if (sampleChars + referenceChars < MinSampleChars)
        {
            result.Error = $"样本内容太少：请选择至少一章有正文的章节，或粘贴一段 {MinSampleChars} 字以上的参考文本。";
            return result;
        }

        string existingGuide = _store.ReadStyleGuide(bookId).Trim();
        bool merge = request.MergeExisting && HasMeaningfulGuide(existingGuide);
        var genre = GenreLibrary.Get(book.Genre);
        string systemPrompt = PromptTemplates.StyleTrainSystemPrompt(book, genre, existingGuide, merge, request.Directives);
        string userPrompt = PromptTemplates.StyleTrainUserPrompt(samples.ToString());

        string raw;
        try
        {
            raw = await _llm.CompleteAsync(
                systemPrompt,
                userPrompt,
                temperature: 0.35,
                maxTokens: null,
                mockHint: "style",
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

        string guide = NormalizeGuide(raw);
        if (guide.Length < 40)
        {
            result.Error = "模型未返回有效的文风指南，请重试或补充更多样本。";
            return result;
        }

        _store.SaveStyleGuide(bookId, guide);
        book.StyleGuide = guide;
        _store.SaveBook(book);

        var summary = new StyleTrainingSummary
        {
            TrainedAt = JsonUtil.Now(),
            SampleChapters = usedChapters,
            SampleChars = sampleChars,
            ReferenceChars = referenceChars,
            Mode = merge ? "merge" : "fresh",
            Directives = (request.Directives ?? "").Trim(),
            Headline = ExtractHeadline(guide),
            Model = _llm.Config.Model,
        };
        _store.SaveStyleTraining(bookId, summary);

        result.Success = true;
        result.Guide = guide;
        result.Summary = summary;
        return result;
    }

    static bool HasMeaningfulGuide(string? guide)
    {
        string t = (guide ?? "").Trim();
        if (t.Length <= 18) return false;
        string rest = t.StartsWith("# 文风指南", StringComparison.Ordinal)
            ? t.Substring("# 文风指南".Length).Trim()
            : t;
        return rest.Length > 10;
    }

    static string NormalizeGuide(string? raw)
    {
        string text = (raw ?? "").Trim();
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            int firstNl = text.IndexOf('\n');
            if (firstNl >= 0) text = text.Substring(firstNl + 1).TrimEnd();
            if (text.EndsWith("```", StringComparison.Ordinal))
                text = text.Substring(0, text.Length - 3).TrimEnd();
        }
        if (text.Length > MaxGuideChars) text = text.Substring(0, MaxGuideChars).TrimEnd();
        if (text.Length == 0) return "";
        int firstLineEnd = text.IndexOf('\n');
        string firstLine = (firstLineEnd < 0 ? text : text.Substring(0, firstLineEnd)).Trim();
        if (!firstLine.StartsWith("#", StringComparison.Ordinal) || !firstLine.Contains("文风", StringComparison.Ordinal))
            text = "# 文风指南\n\n" + text;
        return text.Trim();
    }

    static string ExtractHeadline(string guide)
    {
        var lines = guide.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (!line.StartsWith("##", StringComparison.Ordinal)) continue;
            if (!line.Contains("一句话", StringComparison.Ordinal) && !line.Contains("画像", StringComparison.Ordinal)) continue;
            for (int j = i + 1; j < lines.Length; j++)
            {
                string candidate = lines[j].Trim();
                if (candidate.Length == 0) continue;
                if (candidate.StartsWith("#", StringComparison.Ordinal)) break;
                candidate = candidate.TrimStart('-', '*', ' ', '\t');
                return candidate.Length > 80 ? candidate.Substring(0, 80) + "…" : candidate;
            }
        }
        foreach (var raw in lines)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
            line = line.TrimStart('-', '*', ' ', '\t');
            return line.Length > 80 ? line.Substring(0, 80) + "…" : line;
        }
        return "文风指南已生成";
    }
}

using System;
using System.Globalization;
using NovelAgent.Models;

namespace NovelAgent.Services;

/// <summary>把作品与章节数据汇总为工作台卡片所需的展示模型。</summary>
public sealed class BookOverviewFactory
{
    readonly ChapterFileService _chapters;
    readonly NovelPipeline _pipeline;

    public BookOverviewFactory(ChapterFileService chapters, NovelPipeline pipeline)
    {
        _chapters = chapters;
        _pipeline = pipeline;
    }

    public BookOverview Build(Book book, string? selectedBookId)
    {
        var chapters = _chapters.ListChapters(book.Id);
        var stats = _pipeline.GetStats(book.Id, chapters);
        int target = book.EffectiveTargetChapterCount;
        int wordsPerChapter = book.EffectiveWordsPerChapter;
        book.TargetChapterCount = target;
        book.WordsPerChapter = wordsPerChapter;
        long targetWords = (long)target * wordsPerChapter;
        string targetWordsText = FormatWordCount(targetWords);
        string wordsPerChapterText = FormatNumber(wordsPerChapter) + " 字";
        int averageChapterWords = stats.ChapterCount > 0 ? stats.TotalWords / stats.ChapterCount : 0;
        int wordProgress = targetWords > 0
            ? (int)Math.Round(Math.Min(1.0, stats.TotalWords / (double)targetWords) * 100)
            : 0;
        long remainingWords = Math.Max(0, targetWords - stats.TotalWords);
        string wordProgressText = remainingWords <= 0
            ? $"{wordProgress}% · 已达成目标"
            : $"{wordProgress}% · 剩余 {FormatWordCount(remainingWords)}";
        double scoreSum = 0;
        int scored = 0;
        string updated = book.UpdatedAt;
        foreach (var c in chapters)
        {
            if (c.AuditScore is int s) { scoreSum += s; scored++; }
            if (string.CompareOrdinal(c.UpdatedAt, updated) > 0) updated = c.UpdatedAt;
        }
        string premise = (book.Premise ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        var last = chapters.Count == 0 ? null : chapters[chapters.Count - 1];
        string lastChapter = last is null
            ? "尚无章节"
            : $"最近：第 {last.Number} 章 · {ChapterStatusText.Of(last.Status)} · {last.WordCount} 字 · 记忆 {stats.MemoryCount} 条";
        return new BookOverview
        {
            Book = book,
            Stats = stats,
            GenreLabel = GenreLibrary.Get(book.Genre).Name,
            PremiseText = premise.Length == 0 ? "尚未填写简介" : premise,
            UpdatedText = FormatUpdated(updated),
            ProgressText = $"{stats.ChapterCount} / {target} 章",
            ProgressPercent = (int)Math.Round(Math.Min(1.0, stats.ChapterCount / (double)target) * 100),
            TargetChapterCount = target,
            WordsPerChapter = wordsPerChapter,
            TargetWordCount = targetWords,
            TargetChaptersText = target + " 章",
            TargetWordsText = targetWordsText,
            WordsPerChapterText = wordsPerChapterText,
            TargetSummaryText = $"全书 {targetWordsText} · 每章约 {wordsPerChapterText}",
            AverageChapterText = stats.ChapterCount > 0 ? $"当前均章 {FormatNumber(averageChapterWords)} 字" : "尚无章节",
            WordProgressPercent = wordProgress,
            WordProgressText = wordProgressText,
            LastChapterText = lastChapter,
            IsSelected = book.Id == selectedBookId,
            ScoredChapters = scored,
            AuditScoreSum = scoreSum,
        };
    }

    public static string FormatNumber(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    public static string FormatWordCount(long words)
    {
        if (words <= 0) return "0 字";
        if (words >= 100_000_000)
            return (words / 100_000_000.0).ToString("0.##", CultureInfo.InvariantCulture) + " 亿字";
        if (words >= 10_000)
            return (words / 10_000.0).ToString("0.#", CultureInfo.InvariantCulture) + " 万字";
        return words.ToString("N0", CultureInfo.InvariantCulture) + " 字";
    }

    public static string FormatUpdated(string? updatedAt)
    {
        if (string.IsNullOrWhiteSpace(updatedAt)) return "未记录更新时间";
        if (DateTime.TryParseExact(updatedAt, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
        {
            var now = DateTime.Now;
            if (t.Year != now.Year) return "更新于 " + t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return "更新于 " + t.ToString(t.Date == now.Date ? "HH:mm" : "MM-dd HH:mm", CultureInfo.InvariantCulture);
        }
        return "更新于 " + updatedAt;
    }
}

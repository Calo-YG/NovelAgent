using System.Globalization;

namespace NovelAgent.Models;

/// <summary>工作台上的单部作品总览：作品基本信息 + 统计 + 展示用文案。</summary>
public sealed class BookOverview
{
    public Book Book { get; set; } = new();
    public BookStats Stats { get; set; } = new();
    public string GenreLabel { get; set; } = "";
    public string PremiseText { get; set; } = "";
    public string UpdatedText { get; set; } = "";
    public string ProgressText { get; set; } = "";
    public int ProgressPercent { get; set; }
    public int TargetChapterCount { get; set; }
    public int WordsPerChapter { get; set; }
    public long TargetWordCount { get; set; }
    public string TargetChaptersText { get; set; } = "";
    public string TargetWordsText { get; set; } = "";
    public string WordsPerChapterText { get; set; } = "";
    public string TargetSummaryText { get; set; } = "";
    public string AverageChapterText { get; set; } = "";
    public int WordProgressPercent { get; set; }
    public string WordProgressText { get; set; } = "";
    public string LastChapterText { get; set; } = "";
    public bool IsSelected { get; set; }
    public int ScoredChapters { get; set; }
    public double AuditScoreSum { get; set; }

    public string WordsText => Stats.TotalWords.ToString("N0", CultureInfo.InvariantCulture);

    public string AvgScoreText => Stats.AverageAuditScore > 0
        ? Stats.AverageAuditScore.ToString("0.#", CultureInfo.InvariantCulture)
        : "—";
}

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Serialization;

namespace NovelAgent.Models;

public enum ChapterStatus
{
    Draft,
    Revised,
    Approved,
    Published,
}

public sealed class Book
{
    public const int DefaultTargetChapterCount = 100;
    public const int DefaultWordsPerChapter = 3000;

    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Genre { get; set; } = "xuanhuan";
    public string Premise { get; set; } = "";
    public string TargetAudience { get; set; } = "";
    public string StyleGuide { get; set; } = "";
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public int TargetChapterCount { get; set; } = DefaultTargetChapterCount;
    public int WordsPerChapter { get; set; } = DefaultWordsPerChapter;
    public List<string> Tags { get; set; } = new();

    /// <summary>本书创建的全部 Bot；每本书可拥有多个不同人设的 Bot。</summary>
    public List<BotDefinition> Bots { get; set; } = new();

    /// <summary>本书当前选中的 Bot Id。</summary>
    public string ActiveBotId { get; set; } = "";

    [JsonIgnore]
    public int EffectiveTargetChapterCount => TargetChapterCount > 0 ? TargetChapterCount : DefaultTargetChapterCount;

    [JsonIgnore]
    public int EffectiveWordsPerChapter => WordsPerChapter > 0 ? WordsPerChapter : DefaultWordsPerChapter;

    /// <summary>全书预计字数：全书章节数量 × 每章大概字数。</summary>
    [JsonIgnore]
    public long TargetWordCount => (long)EffectiveTargetChapterCount * EffectiveWordsPerChapter;
}

public sealed class Chapter
{
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public ChapterStatus Status { get; set; } = ChapterStatus.Draft;
    public int? AuditScore { get; set; }
    public string Summary { get; set; } = "";
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";

    public int WordCount => CountWords(Content);

    public static int CountWords(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int count = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c)) continue;
            if (c is '#' or '*' or '-' or '>' or '`' or '_' or '|') continue;
            count++;
        }
        return count;
    }
}

public enum AuditSeverity
{
    Info,
    Minor,
    Major,
    Critical,
}

public sealed class AuditIssue
{
    public string Id { get; set; } = "";
    public string Dimension { get; set; } = "";
    public AuditSeverity Severity { get; set; } = AuditSeverity.Minor;
    public string Description { get; set; } = "";
    public string Suggestion { get; set; } = "";
    public string? Excerpt { get; set; }
    public string Source { get; set; } = "auditor";
}

public sealed class AuditResult
{
    public int ChapterNumber { get; set; }
    public int Score { get; set; } = 100;
    public List<AuditIssue> Issues { get; set; } = new();
    public string Summary { get; set; } = "";
    public string AuditedAt { get; set; } = "";

    public int CriticalCount => CountBy(AuditSeverity.Critical);
    public int MajorCount => CountBy(AuditSeverity.Major);
    public int MinorCount => CountBy(AuditSeverity.Minor);

    int CountBy(AuditSeverity severity)
    {
        int n = 0;
        for (int i = 0; i < Issues.Count; i++)
            if (Issues[i].Severity == severity) n++;
        return n;
    }
}

public sealed class BookStats
{
    public int ChapterCount { get; set; }
    public int TotalWords { get; set; }
    public int ApprovedCount { get; set; }
    public int DraftCount { get; set; }
    public int CharacterCount { get; set; }
    public int MemoryCount { get; set; }
    public int OpenForeshadowingCount { get; set; }
    public int ActiveSubplotCount { get; set; }
    public int GrowthCount { get; set; }
    public double AverageAuditScore { get; set; }
}

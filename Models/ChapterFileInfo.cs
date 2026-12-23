namespace NovelAgent.Models;

public sealed class ChapterFileInfo
{
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string FileName { get; set; } = "";
    public string FilePath { get; set; } = "";
    public ChapterStatus Status { get; set; }
    public int? AuditScore { get; set; }
    public int WordCount { get; set; }
    public string Summary { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public long FileSize { get; set; }
}

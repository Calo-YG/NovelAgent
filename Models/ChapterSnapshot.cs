namespace NovelAgent.Models;

/// <summary>章节历史版本：保存、修订或重写章节前自动留存的旧内容快照。</summary>
public sealed class ChapterSnapshot
{
    public int ChapterNumber { get; set; }
    public string FileName { get; set; } = "";
    public string SavedAt { get; set; } = "";
    public string Title { get; set; } = "";
    public int WordCount { get; set; }
    public string Preview { get; set; } = "";
    public long FileSize { get; set; }
}

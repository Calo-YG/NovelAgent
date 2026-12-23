namespace NovelAgent.Models;

public enum SearchHitKind
{
    Chapter,
    Doc,
    Memory,
}

/// <summary>全书搜索命中的一条结果。</summary>
public sealed class SearchHit
{
    public string Key { get; set; } = "";
    public SearchHitKind Kind { get; set; } = SearchHitKind.Chapter;
    public string KindLabel { get; set; } = "";
    public string Title { get; set; } = "";
    public string Snippet { get; set; } = "";
    public string Location { get; set; } = "";
    public int ChapterNumber { get; set; }
    public int DocIndex { get; set; } = -1;
}

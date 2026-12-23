namespace NovelAgent.Models;

/// <summary>章节状态的中文显示文案。</summary>
public static class ChapterStatusText
{
    public static string Of(ChapterStatus status) => status switch
    {
        ChapterStatus.Draft => "草稿",
        ChapterStatus.Revised => "已修订",
        ChapterStatus.Approved => "已批准",
        ChapterStatus.Published => "已发布",
        _ => status.ToString(),
    };
}

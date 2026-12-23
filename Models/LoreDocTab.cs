namespace NovelAgent.Models;

/// <summary>资料库「设定文档」中的一个文档标签。</summary>
public sealed class LoreDocTab
{
    public LoreDocTab(int index, string title, string file)
    {
        Index = index;
        Title = title;
        File = file;
    }

    public int Index { get; }
    public string Title { get; }
    public string File { get; }
}
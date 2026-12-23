namespace NovelAgent.Models;

/// <summary>网络书籍探索结果条目。</summary>
public sealed class WebBookCandidate
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Author { get; set; } = "";
    public string Extra { get; set; } = "";
    public string Source { get; set; } = "Project Gutenberg";
    public string Url => "https://www.gutenberg.org/ebooks/" + Id;
    public string MetaText
    {
        get
        {
            bool hasAuthor = !string.IsNullOrWhiteSpace(Author);
            bool hasExtra = !string.IsNullOrWhiteSpace(Extra);
            if (hasAuthor && hasExtra) return Author + " · " + Extra;
            return hasAuthor ? Author : hasExtra ? Extra : "公开版权书籍";
        }
    }
}

/// <summary>从网络书籍抓取到的正文节选与元数据。</summary>
public sealed class WebBookExcerpt
{
    public bool Success { get; set; }
    public string Error { get; set; } = "";
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Author { get; set; } = "";
    public string Language { get; set; } = "";
    public string Text { get; set; } = "";
    public int TotalChars { get; set; }
    public string Source { get; set; } = "Project Gutenberg";
}

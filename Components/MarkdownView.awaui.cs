using System.Collections.Generic;
using NovelAgent.Models;
using NovelAgent.Services;

namespace NovelAgent.Components;

public partial class MarkdownView
{
    public string Content { get; set; } = "";
    public string Class { get; set; } = "";

    public List<MarkdownBlock> Blocks() => MarkdownParser.ParseCached(Content);

    public string BodyClass() => string.IsNullOrWhiteSpace(Class) ? "md-body" : "md-body " + Class;
}

using System;
using System.Collections.Generic;

namespace NovelAgent.Models;

public enum MarkdownBlockKind
{
    Paragraph,
    Heading,
    ListItem,
    OrderedItem,
    Quote,
    Code,
    Divider,
    Table,
}

public sealed class MarkdownInline
{
    public int Index { get; set; }
    public string Text { get; set; } = "";
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public bool Strike { get; set; }
    public bool Code { get; set; }
    public bool Link { get; set; }

    public string Class
    {
        get
        {
            var parts = new List<string> { "md-run" };
            if (Bold) parts.Add("md-bold");
            if (Italic) parts.Add("md-italic");
            if (Strike) parts.Add("md-strike");
            if (Code) parts.Add("md-code");
            if (Link) parts.Add("md-link");
            return string.Join(" ", parts);
        }
    }
}

public sealed class MarkdownTableCell
{
    public int Index { get; set; }
    public List<MarkdownInline> Inlines { get; set; } = new();
}

public sealed class MarkdownTableRow
{
    public int Index { get; set; }
    public bool Header { get; set; }
    public List<MarkdownTableCell> Cells { get; set; } = new();

    public string Class => Header ? "md-tr md-tr-head" : "md-tr";
}

public sealed class MarkdownBlock
{
    public int Index { get; set; }
    public MarkdownBlockKind Kind { get; set; }
    public int Level { get; set; }
    public string Marker { get; set; } = "";
    public string Text { get; set; } = "";
    public string Language { get; set; } = "";
    public List<MarkdownInline> Inlines { get; set; } = new();
    public List<MarkdownTableRow> TableRows { get; set; } = new();

    public bool IsParagraph => Kind == MarkdownBlockKind.Paragraph;
    public bool IsHeading => Kind == MarkdownBlockKind.Heading;
    public bool IsListItem => Kind == MarkdownBlockKind.ListItem;
    public bool IsOrderedItem => Kind == MarkdownBlockKind.OrderedItem;
    public bool IsQuote => Kind == MarkdownBlockKind.Quote;
    public bool IsCode => Kind == MarkdownBlockKind.Code;
    public bool IsDivider => Kind == MarkdownBlockKind.Divider;
    public bool IsTable => Kind == MarkdownBlockKind.Table;

    public string Class => Kind switch
    {
        MarkdownBlockKind.Heading => "md-h md-h" + Math.Clamp(Level, 1, 6),
        MarkdownBlockKind.Quote => "md-quote",
        MarkdownBlockKind.ListItem or MarkdownBlockKind.OrderedItem => "md-li md-li-" + Math.Clamp(Level, 0, 4),
        MarkdownBlockKind.Code => "md-code-wrap",
        MarkdownBlockKind.Divider => "md-hr",
        MarkdownBlockKind.Table => "md-table",
        _ => "md-p",
    };
}

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using NovelAgent.Models;

namespace NovelAgent.Services;

/// <summary>
/// 轻量 Markdown 解析器：把设定文档与会话回复中的 Markdown 转成可直接渲染的正文块与内联样式。
/// 支持标题、段落、列表、引用、代码块、分隔线、表格与常见内联语法。
/// </summary>
public static class MarkdownParser
{
    static readonly Regex HeadingRegex = new(@"^\s{0,3}(#{1,6})\s+(.*?)\s*#*\s*$", RegexOptions.Compiled);
    static readonly Regex QuoteRegex = new(@"^\s{0,3}>\s?(.*)$", RegexOptions.Compiled);
    static readonly Regex ListRegex = new(@"^(\s*)([-*+]|\d+[.)])\s+(.*)$", RegexOptions.Compiled);
    static readonly Regex TableSeparatorCellRegex = new(@"^:?-{1,}:?$", RegexOptions.Compiled);

    const int CacheLimit = 256;
    static readonly object CacheLock = new();
    static readonly Dictionary<string, List<MarkdownBlock>> Cache = new();
    static readonly Queue<string> CacheOrder = new();

    public static List<MarkdownBlock> ParseCached(string? markdown)
    {
        string key = markdown ?? "";
        lock (CacheLock)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
        }

        var parsed = Parse(key);
        lock (CacheLock)
        {
            if (!Cache.ContainsKey(key))
            {
                Cache[key] = parsed;
                CacheOrder.Enqueue(key);
                while (Cache.Count > CacheLimit && CacheOrder.Count > 0)
                {
                    string oldest = CacheOrder.Dequeue();
                    Cache.Remove(oldest);
                }
            }
        }
        return parsed;
    }

    public static List<MarkdownBlock> Parse(string? markdown)
    {
        var blocks = new List<MarkdownBlock>();
        if (string.IsNullOrWhiteSpace(markdown)) return blocks;

        string normalized = markdown.Replace("\r\n", "\n").Replace('\r', '\n');
        string[] lines = normalized.Split('\n');
        var paragraph = new List<string>();
        int index = 0;

        void FlushParagraph()
        {
            if (paragraph.Count == 0) return;
            string text = string.Join("\n", paragraph);
            paragraph.Clear();
            blocks.Add(new MarkdownBlock
            {
                Index = index++,
                Kind = MarkdownBlockKind.Paragraph,
                Text = text,
                Inlines = ParseInlines(text),
            });
        }

        int i = 0;
        while (i < lines.Length)
        {
            string raw = lines[i];
            string trimmed = raw.TrimEnd();

            if (IsFenceStart(trimmed, out char fenceChar, out int fenceLen, out string language))
            {
                FlushParagraph();
                var code = new StringBuilder();
                i++;
                while (i < lines.Length && !IsFenceEnd(lines[i], fenceChar, fenceLen))
                {
                    code.AppendLine(lines[i].TrimEnd());
                    i++;
                }
                if (i < lines.Length) i++;
                blocks.Add(new MarkdownBlock
                {
                    Index = index++,
                    Kind = MarkdownBlockKind.Code,
                    Language = language,
                    Text = code.ToString().TrimEnd('\n'),
                });
                continue;
            }

            if (trimmed.Trim().Length == 0)
            {
                FlushParagraph();
                i++;
                continue;
            }

            var heading = HeadingRegex.Match(trimmed);
            if (heading.Success)
            {
                FlushParagraph();
                string text = heading.Groups[2].Value.Trim();
                blocks.Add(new MarkdownBlock
                {
                    Index = index++,
                    Kind = MarkdownBlockKind.Heading,
                    Level = heading.Groups[1].Value.Length,
                    Text = text,
                    Inlines = ParseInlines(text),
                });
                i++;
                continue;
            }

            if (paragraph.Count == 1 && TrySetextLevel(trimmed, out int setextLevel))
            {
                string text = paragraph[0].Trim();
                paragraph.Clear();
                blocks.Add(new MarkdownBlock
                {
                    Index = index++,
                    Kind = MarkdownBlockKind.Heading,
                    Level = setextLevel,
                    Text = text,
                    Inlines = ParseInlines(text),
                });
                i++;
                continue;
            }

            if (IsHorizontalRule(trimmed))
            {
                FlushParagraph();
                blocks.Add(new MarkdownBlock { Index = index++, Kind = MarkdownBlockKind.Divider });
                i++;
                continue;
            }

            if (trimmed.Contains('|') && i + 1 < lines.Length && IsTableSeparator(lines[i + 1]))
            {
                FlushParagraph();
                var rows = new List<MarkdownTableRow>();
                rows.Add(ParseTableRow(trimmed, true, rows.Count));
                i += 2;
                while (i < lines.Length && lines[i].Contains('|') && lines[i].Trim().Length > 0)
                {
                    rows.Add(ParseTableRow(lines[i], false, rows.Count));
                    i++;
                }
                blocks.Add(new MarkdownBlock
                {
                    Index = index++,
                    Kind = MarkdownBlockKind.Table,
                    TableRows = rows,
                });
                continue;
            }

            var quote = QuoteRegex.Match(trimmed);
            if (quote.Success)
            {
                FlushParagraph();
                var quoteLines = new List<string>();
                while (i < lines.Length)
                {
                    var m = QuoteRegex.Match(lines[i].TrimEnd());
                    if (!m.Success) break;
                    quoteLines.Add(m.Groups[1].Value);
                    i++;
                }
                string text = string.Join("\n", quoteLines);
                blocks.Add(new MarkdownBlock
                {
                    Index = index++,
                    Kind = MarkdownBlockKind.Quote,
                    Text = text,
                    Inlines = ParseInlines(text),
                });
                continue;
            }

            var list = ListRegex.Match(raw);
            if (list.Success)
            {
                FlushParagraph();
                bool ordered = char.IsDigit(list.Groups[2].Value[0]);
                string marker = ordered ? list.Groups[2].Value : "•";
                string text = list.Groups[3].Value;
                if (!ordered)
                {
                    if (text.StartsWith("[ ] ", StringComparison.Ordinal)) { marker = "☐"; text = text.Substring(4); }
                    else if (text.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase)) { marker = "☑"; text = text.Substring(4); }
                }
                string indentText = list.Groups[1].Value.Replace("\t", "    ");
                int level = Math.Clamp(indentText.Length / 2, 0, 4);
                blocks.Add(new MarkdownBlock
                {
                    Index = index++,
                    Kind = ordered ? MarkdownBlockKind.OrderedItem : MarkdownBlockKind.ListItem,
                    Level = level,
                    Marker = marker,
                    Text = text,
                    Inlines = ParseInlines(text),
                });
                i++;
                continue;
            }

            if (blocks.Count > 0 && char.IsWhiteSpace(raw[0]) && trimmed.Trim().Length > 0)
            {
                var last = blocks[^1];
                if (last.Kind == MarkdownBlockKind.ListItem || last.Kind == MarkdownBlockKind.OrderedItem)
                {
                    last.Text = last.Text + "\n" + trimmed.Trim();
                    last.Inlines = ParseInlines(last.Text);
                    i++;
                    continue;
                }
            }

            paragraph.Add(trimmed);
            i++;
        }

        FlushParagraph();
        return blocks;
    }

    static bool IsFenceStart(string line, out char fenceChar, out int fenceLen, out string language)
    {
        fenceChar = '\0';
        fenceLen = 0;
        language = "";
        string t = line.TrimStart();
        if (t.Length < 3) return false;
        char c = t[0];
        if (c != '`' && c != '~') return false;
        int n = 0;
        while (n < t.Length && t[n] == c) n++;
        if (n < 3) return false;
        fenceChar = c;
        fenceLen = n;
        language = t.Substring(n).Trim();
        return true;
    }

    static bool IsFenceEnd(string line, char fenceChar, int fenceLen)
    {
        string t = line.Trim();
        if (t.Length < fenceLen) return false;
        int n = 0;
        while (n < t.Length && t[n] == fenceChar) n++;
        if (n < fenceLen) return false;
        return t.Substring(n).Trim().Length == 0;
    }

    static bool TrySetextLevel(string line, out int level)
    {
        level = 0;
        string t = line.Trim();
        if (t.Length < 3) return false;
        if (t[0] == '=' && IsRepeatedChar(t, '=')) { level = 1; return true; }
        if (t[0] == '-' && IsRepeatedChar(t, '-')) { level = 2; return true; }
        return false;
    }

    static bool IsHorizontalRule(string line)
    {
        string t = line.Trim();
        if (t.Length < 3) return false;
        char c = t[0];
        if (c != '-' && c != '*' && c != '_') return false;
        int count = 0;
        foreach (char ch in t)
        {
            if (ch == c) count++;
            else if (!char.IsWhiteSpace(ch)) return false;
        }
        return count >= 3;
    }

    static bool IsRepeatedChar(string text, char c)
    {
        if (text.Length == 0) return false;
        foreach (char ch in text)
            if (ch != c) return false;
        return true;
    }

    static bool IsTableSeparator(string line)
    {
        string t = line.Trim();
        if (t.Length == 0 || !t.Contains('-')) return false;
        if (!t.Contains('|') && !t.Contains(':')) return false;
        var cells = SplitTableCells(t);
        if (cells.Count == 0) return false;
        foreach (string cell in cells)
            if (!TableSeparatorCellRegex.IsMatch(cell.Trim())) return false;
        return true;
    }

    static List<string> SplitTableCells(string line)
    {
        string t = line.Trim();
        if (t.StartsWith("|", StringComparison.Ordinal)) t = t.Substring(1);
        if (t.EndsWith("|", StringComparison.Ordinal)) t = t.Substring(0, t.Length - 1);

        var cells = new List<string>();
        var sb = new StringBuilder();
        bool escaped = false;
        foreach (char ch in t)
        {
            if (escaped)
            {
                sb.Append(ch);
                escaped = false;
                continue;
            }
            if (ch == '\\')
            {
                escaped = true;
                sb.Append(ch);
                continue;
            }
            if (ch == '|')
            {
                cells.Add(sb.ToString().Trim());
                sb.Clear();
                continue;
            }
            sb.Append(ch);
        }
        cells.Add(sb.ToString().Trim());
        return cells;
    }

    static MarkdownTableRow ParseTableRow(string line, bool header, int rowIndex)
    {
        var row = new MarkdownTableRow { Index = rowIndex, Header = header };
        var cells = SplitTableCells(line);
        for (int i = 0; i < cells.Count; i++)
        {
            row.Cells.Add(new MarkdownTableCell
            {
                Index = i,
                Inlines = ParseInlines(cells[i]),
            });
        }
        return row;
    }

    public static List<MarkdownInline> ParseInlines(string? text)
    {
        var runs = new List<MarkdownInline>();
        if (string.IsNullOrEmpty(text)) return runs;

        var sb = new StringBuilder();
        void Flush()
        {
            if (sb.Length == 0) return;
            runs.Add(new MarkdownInline { Text = sb.ToString() });
            sb.Clear();
        }

        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];

            if (c == '\\' && i + 1 < text.Length && IsEscapable(text[i + 1]))
            {
                sb.Append(text[i + 1]);
                i += 2;
                continue;
            }

            if (c == '<' && TryConsumeHtmlBreak(text, i, out int breakEnd))
            {
                sb.Append('\n');
                i = breakEnd;
                continue;
            }

            if (c == '`')
            {
                int run = CountRun(text, i, '`');
                int fenceLen = run;
                int searchFrom = i + fenceLen;
                int close = -1;
                while (searchFrom < text.Length)
                {
                    int pos = text.IndexOf('`', searchFrom);
                    if (pos < 0) break;
                    int closeRun = CountRun(text, pos, '`');
                    if (closeRun == fenceLen) { close = pos; break; }
                    searchFrom = pos + closeRun;
                }
                if (close > i + fenceLen)
                {
                    Flush();
                    string code = text.Substring(i + fenceLen, close - i - fenceLen);
                    if (code.Length > 1 && code.StartsWith(" ", StringComparison.Ordinal) && code.EndsWith(" ", StringComparison.Ordinal) && code.Trim().Length > 0)
                        code = code.Substring(1, code.Length - 2);
                    runs.Add(new MarkdownInline { Text = code, Code = true });
                    i = close + fenceLen;
                    continue;
                }
            }

            if (c == '!' && i + 1 < text.Length && text[i + 1] == '[')
            {
                if (TryParseLink(text, i + 1, out string alt, out string imageUrl, out int linkEnd))
                {
                    Flush();
                    runs.Add(new MarkdownInline { Text = alt.Length > 0 ? alt : imageUrl });
                    i = linkEnd;
                    continue;
                }
            }

            if (c == '[')
            {
                if (TryParseLink(text, i, out string label, out string url, out int linkEnd))
                {
                    Flush();
                    foreach (var inner in ParseInlines(label))
                    {
                        inner.Link = true;
                        runs.Add(inner);
                    }
                    i = linkEnd;
                    continue;
                }
            }

            if (c == '~' && i + 1 < text.Length && text[i + 1] == '~')
            {
                if (TryFindClosing(text, i, 2, '~', out int closeStart, out int closeEnd))
                {
                    Flush();
                    string inner = text.Substring(i + 2, closeStart - i - 2);
                    if (inner.Trim().Length > 0)
                    {
                        AddStyled(runs, inner, strike: true);
                        i = closeEnd;
                        continue;
                    }
                }
            }

            if (c == '*' || c == '_')
            {
                int run = CountRun(text, i, c);
                int maxDelim = Math.Min(run, 3);
                bool matched = false;
                for (int len = maxDelim; len >= 1; len--)
                {
                    if (c == '_' && i > 0 && char.IsLetterOrDigit(text[i - 1])) continue;
                    if (!TryFindClosing(text, i, len, c, out int closeStart, out int closeEnd)) continue;
                    string inner = text.Substring(i + len, closeStart - i - len);
                    if (inner.Trim().Length == 0) continue;
                    if (c == '_' && closeEnd < text.Length && char.IsLetterOrDigit(text[closeEnd])) continue;
                    Flush();
                    AddStyled(runs, inner, bold: len >= 2, italic: len == 1 || len >= 3);
                    i = closeEnd;
                    matched = true;
                    break;
                }
                if (matched) continue;
            }

            sb.Append(c);
            i++;
        }

        Flush();
        return MergeRuns(runs);
    }

    static void AddStyled(List<MarkdownInline> target, string inner, bool bold = false, bool italic = false, bool strike = false)
    {
        foreach (var run in ParseInlines(inner))
        {
            target.Add(new MarkdownInline
            {
                Text = run.Text,
                Bold = run.Bold || bold,
                Italic = run.Italic || italic,
                Strike = run.Strike || strike,
                Code = run.Code,
                Link = run.Link,
            });
        }
    }

    static List<MarkdownInline> MergeRuns(List<MarkdownInline> runs)
    {
        var merged = new List<MarkdownInline>();
        foreach (var run in runs)
        {
            if (run.Text.Length == 0) continue;
            if (merged.Count > 0 && SameStyle(merged[^1], run))
            {
                merged[^1].Text += run.Text;
                continue;
            }
            run.Index = merged.Count;
            merged.Add(run);
        }
        return merged;
    }

    static bool SameStyle(MarkdownInline a, MarkdownInline b) =>
        a.Bold == b.Bold && a.Italic == b.Italic && a.Strike == b.Strike && a.Code == b.Code && a.Link == b.Link;

    static bool TryFindClosing(string text, int openIndex, int delimLen, char c, out int closeStart, out int closeEnd)
    {
        closeStart = -1;
        closeEnd = -1;
        int searchFrom = openIndex + delimLen;
        while (searchFrom < text.Length)
        {
            int pos = text.IndexOf(c, searchFrom);
            if (pos < 0) return false;
            int runLen = CountRun(text, pos, c);
            if (runLen >= delimLen)
            {
                int start = pos + runLen - delimLen;
                if (start > openIndex + delimLen)
                {
                    closeStart = start;
                    closeEnd = start + delimLen;
                    return true;
                }
            }
            searchFrom = pos + runLen;
        }
        return false;
    }

    static bool TryParseLink(string text, int openBracket, out string label, out string url, out int endIndex)
    {
        label = "";
        url = "";
        endIndex = openBracket;
        if (openBracket < 0 || openBracket >= text.Length || text[openBracket] != '[') return false;

        int depth = 0;
        int closeBracket = -1;
        for (int i = openBracket; i < text.Length; i++)
        {
            if (text[i] == '[') depth++;
            else if (text[i] == ']')
            {
                depth--;
                if (depth == 0) { closeBracket = i; break; }
            }
        }
        if (closeBracket < 0 || closeBracket + 1 >= text.Length || text[closeBracket + 1] != '(') return false;

        int closeParen = -1;
        int parenDepth = 0;
        for (int i = closeBracket + 1; i < text.Length; i++)
        {
            if (text[i] == '(') parenDepth++;
            else if (text[i] == ')')
            {
                parenDepth--;
                if (parenDepth == 0) { closeParen = i; break; }
            }
        }
        if (closeParen < 0) return false;

        label = text.Substring(openBracket + 1, closeBracket - openBracket - 1);
        url = text.Substring(closeBracket + 2, closeParen - closeBracket - 2).Trim();
        endIndex = closeParen + 1;
        return true;
    }

    static bool TryConsumeHtmlBreak(string text, int index, out int endIndex)
    {
        endIndex = index;
        string[] tags = { "<br>", "<br/>", "<br />", "<BR>", "<BR/>", "<BR />" };
        foreach (string tag in tags)
        {
            if (index + tag.Length <= text.Length && string.CompareOrdinal(text, index, tag, 0, tag.Length) == 0)
            {
                endIndex = index + tag.Length;
                return true;
            }
        }
        return false;
    }

    static int CountRun(string text, int start, char c)
    {
        int n = 0;
        while (start + n < text.Length && text[start + n] == c) n++;
        return n;
    }

    static bool IsEscapable(char c) =>
        c is '\\' or '`' or '*' or '_' or '{' or '}' or '[' or ']' or '(' or ')' or '#' or '+' or '-' or '.' or '!' or '>' or '~' or '|';
}

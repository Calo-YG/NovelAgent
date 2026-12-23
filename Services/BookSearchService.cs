using System;
using System.Collections.Generic;
using NovelAgent.Models;

namespace NovelAgent.Services;

/// <summary>在当前作品内搜索章节、设定文档与长篇记忆。</summary>
public sealed class BookSearchService
{
    readonly BookWorkspaceStore _store;
    readonly ChapterFileService _chapters;
    readonly MemoryStore _memory;

    public BookSearchService(BookWorkspaceStore store, ChapterFileService chapters, MemoryStore memory)
    {
        _store = store;
        _chapters = chapters;
        _memory = memory;
    }

    public List<SearchHit> Search(string bookId, string? query, int limit = 80)
    {
        var hits = new List<SearchHit>();
        string q = (query ?? "").Trim();
        if (string.IsNullOrWhiteSpace(bookId) || q.Length == 0 || limit <= 0) return hits;

        int seq = 0;
        void Add(SearchHitKind kind, string label, string title, string snippet, string location, int chapterNumber = 0, int docIndex = -1)
        {
            if (hits.Count >= limit) return;
            hits.Add(new SearchHit
            {
                Key = "hit_" + (seq++),
                Kind = kind,
                KindLabel = label,
                Title = title,
                Snippet = snippet,
                Location = location,
                ChapterNumber = chapterNumber,
                DocIndex = docIndex,
            });
        }

        foreach (var info in _chapters.ListChapters(bookId))
        {
            if (hits.Count >= limit) break;
            var ch = _chapters.ReadChapter(bookId, info.Number);
            if (ch is null) continue;
            string title = $"第 {ch.Number} 章 · {ch.Title}";
            if (Contains(ch.Title, q))
            {
                Add(SearchHitKind.Chapter, "章节", title, "标题匹配：" + ch.Title, "正文", ch.Number);
                continue;
            }
            string? snippet = Snippet(ch.Content, q);
            if (snippet is not null)
                Add(SearchHitKind.Chapter, "章节", title, snippet, "正文", ch.Number);
        }

        var docs = new (int Index, string Title, string File)[]
        {
            (0, "大纲", BookWorkspaceStore.OutlineFile),
            (1, "世界观设定", BookWorkspaceStore.WorldSettingFile),
            (2, "人物设定", BookWorkspaceStore.CharactersFile),
            (3, "本书规则", BookWorkspaceStore.BookRulesFile),
            (4, "文风指南", BookWorkspaceStore.StyleGuideFile),
            (5, "拆书报告", BookWorkspaceStore.DeconstructionFile),
        };
        foreach (var (index, title, file) in docs)
        {
            if (hits.Count >= limit) break;
            string? snippet = Snippet(_store.ReadDoc(bookId, file), q);
            if (snippet is not null)
                Add(SearchHitKind.Doc, "设定", title, snippet, "资料库", docIndex: index);
        }

        var bundle = _memory.Load(bookId);
        foreach (var c in bundle.Characters)
        {
            if (hits.Count >= limit) break;
            string text = string.Join(" ", c.Name, c.Description, c.Personality, c.Motivation, c.Background, c.SpeechStyle, c.Relationships);
            string? snippet = Snippet(text, q);
            if (snippet is not null)
                Add(SearchHitKind.Memory, "人物", "人物 · " + Display(c.Name), snippet, "资料库 · 长篇记忆");
        }
        foreach (var f in bundle.Foreshadowing)
        {
            if (hits.Count >= limit) break;
            string? snippet = Snippet(string.Join(" ", f.Title, f.Description, f.Payoff, f.Notes), q);
            if (snippet is not null)
                Add(SearchHitKind.Memory, "伏笔", "伏笔 · " + Display(f.Title), snippet, "资料库 · 长篇记忆");
        }
        foreach (var sp in bundle.Subplots)
        {
            if (hits.Count >= limit) break;
            string? snippet = Snippet(string.Join(" ", sp.Title, sp.Description, sp.Line, sp.Progress), q);
            if (snippet is not null)
                Add(SearchHitKind.Memory, "支线", "支线 · " + Display(sp.Title), snippet, "资料库 · 长篇记忆");
        }
        foreach (var m in bundle.Memories)
        {
            if (hits.Count >= limit) break;
            string? snippet = Snippet(string.Join(" ", m.Title, m.Content), q);
            if (snippet is not null)
                Add(SearchHitKind.Memory, "记忆", "记忆 · " + Display(m.Title), snippet, "资料库 · 长篇记忆");
        }
        foreach (var s in bundle.Summaries)
        {
            if (hits.Count >= limit) break;
            string? snippet = Snippet(string.Join(" ", s.Title, s.Summary, s.EndingHook), q);
            if (snippet is not null)
                Add(SearchHitKind.Memory, "摘要", $"第 {s.ChapterNumber} 章摘要", snippet, "资料库 · 长篇记忆");
        }
        foreach (var t in bundle.Timeline)
        {
            if (hits.Count >= limit) break;
            string? snippet = Snippet(string.Join(" ", t.Time, t.Title, t.Description, t.Location), q);
            if (snippet is not null)
                Add(SearchHitKind.Memory, "时间线", "时间线 · " + Display(t.Title), snippet, "资料库 · 长篇记忆");
        }

        return hits;
    }

    static string Display(string? value) => string.IsNullOrWhiteSpace(value) ? "未命名" : value.Trim();

    static bool Contains(string? text, string q) =>
        !string.IsNullOrEmpty(text) && text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;

    static string? Snippet(string? text, string q)
    {
        if (string.IsNullOrEmpty(text)) return null;
        int i = text.IndexOf(q, StringComparison.OrdinalIgnoreCase);
        if (i < 0) return null;
        int start = Math.Max(0, i - 18);
        int len = Math.Min(text.Length - start, q.Length + 44);
        string s = text.Substring(start, len).Replace("\r", " ").Replace("\n", " ").Trim();
        if (start > 0) s = "…" + s;
        if (start + len < text.Length) s += "…";
        return s;
    }
}

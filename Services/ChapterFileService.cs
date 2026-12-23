using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NovelAgent.Models;

namespace NovelAgent.Services;

public sealed class ChapterFileService
{
    readonly BookWorkspaceStore _store;

    public ChapterFileService(BookWorkspaceStore store)
    {
        _store = store;
    }

    public string GetChaptersDirectory(string bookId) => _store.GetChaptersDir(bookId);

    public string GetChapterPath(string bookId, int number) =>
        Path.Combine(_store.GetChaptersDir(bookId), $"ch{number:000}.md");

    public bool ChapterExists(string bookId, int number) => File.Exists(GetChapterPath(bookId, number));

    public int GetNextChapterNumber(string bookId)
    {
        int max = 0;
        foreach (var info in ListChapters(bookId))
            if (info.Number > max) max = info.Number;
        return max + 1;
    }

    public List<ChapterFileInfo> ListChapters(string bookId)
    {
        var result = new List<ChapterFileInfo>();
        var dir = _store.GetChaptersDir(bookId);
        if (!Directory.Exists(dir)) return result;

        foreach (var path in Directory.GetFiles(dir, "ch*.md"))
        {
            if (!TryParseNumber(Path.GetFileName(path), out int number)) continue;
            var chapter = ReadChapterFile(path, number);
            var fileInfo = new FileInfo(path);
            result.Add(new ChapterFileInfo
            {
                Number = number,
                Title = chapter.Title,
                FileName = fileInfo.Name,
                FilePath = path,
                Status = chapter.Status,
                AuditScore = chapter.AuditScore,
                WordCount = chapter.WordCount,
                Summary = chapter.Summary,
                UpdatedAt = chapter.UpdatedAt,
                FileSize = fileInfo.Length,
            });
        }
        result.Sort((a, b) => a.Number.CompareTo(b.Number));
        return result;
    }

    public Chapter? ReadChapter(string bookId, int number)
    {
        var path = GetChapterPath(bookId, number);
        if (!File.Exists(path)) return null;
        return ReadChapterFile(path, number);
    }

    public Chapter SaveChapter(string bookId, Chapter chapter)
    {
        if (chapter.Number <= 0) chapter.Number = GetNextChapterNumber(bookId);
        Directory.CreateDirectory(_store.GetChaptersDir(bookId));
        chapter.UpdatedAt = JsonUtil.Now();
        if (string.IsNullOrEmpty(chapter.CreatedAt)) chapter.CreatedAt = chapter.UpdatedAt;
        if (string.IsNullOrWhiteSpace(chapter.Title)) chapter.Title = $"第{chapter.Number}章";
        var path = GetChapterPath(bookId, chapter.Number);
        if (File.Exists(path))
        {
            var existing = ReadChapterFile(path, chapter.Number);
            bool changed = !string.Equals(existing.Content ?? "", chapter.Content ?? "", StringComparison.Ordinal)
                || !string.Equals(existing.Title ?? "", chapter.Title ?? "", StringComparison.Ordinal);
            if (changed) SnapshotExisting(bookId, chapter.Number, path);
        }
        File.WriteAllText(path, SerializeChapter(chapter), new UTF8Encoding(false));
        return chapter;
    }

    public Chapter CreateChapter(string bookId, int? number = null, string? title = null, string? content = null)
    {
        int n = number ?? GetNextChapterNumber(bookId);
        var chapter = new Chapter
        {
            Number = n,
            Title = string.IsNullOrWhiteSpace(title) ? $"第{n}章" : title!,
            Content = content ?? "",
            Status = ChapterStatus.Draft,
            CreatedAt = JsonUtil.Now(),
            UpdatedAt = JsonUtil.Now(),
        };
        return SaveChapter(bookId, chapter);
    }

    public bool RenameChapter(string bookId, int number, string newTitle)
    {
        var chapter = ReadChapter(bookId, number);
        if (chapter is null) return false;
        chapter.Title = string.IsNullOrWhiteSpace(newTitle) ? $"第{number}章" : newTitle.Trim();
        SaveChapter(bookId, chapter);
        return true;
    }

    public bool DeleteChapter(string bookId, int number)
    {
        var path = GetChapterPath(bookId, number);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        var auditPath = Path.Combine(_store.GetAuditsDir(bookId), $"ch{number:000}.json");
        if (File.Exists(auditPath)) File.Delete(auditPath);
        var historyDir = GetHistoryDir(bookId, number);
        if (Directory.Exists(historyDir)) Directory.Delete(historyDir, true);
        return true;
    }

    public bool ReorderChapters(string bookId, IReadOnlyList<int> newOrder)
    {
        var chapters = new List<Chapter>();
        foreach (int n in newOrder)
        {
            var ch = ReadChapter(bookId, n);
            if (ch is not null) chapters.Add(ch);
        }
        if (chapters.Count == 0) return false;

        var dir = _store.GetChaptersDir(bookId);
        var temp = new List<(int NewNumber, string Content)>();
        for (int i = 0; i < chapters.Count; i++)
        {
            var ch = chapters[i];
            ch.Number = i + 1;
            temp.Add((ch.Number, SerializeChapter(ch)));
        }

        foreach (var path in Directory.GetFiles(dir, "ch*.md"))
            File.Delete(path);

        foreach (var (newNumber, content) in temp)
            File.WriteAllText(GetChapterPath(bookId, newNumber), content, new UTF8Encoding(false));

        return true;
    }

    public Chapter? ImportChapter(string bookId, string sourcePath, int? number = null)
    {
        if (!File.Exists(sourcePath)) return null;
        string text = File.ReadAllText(sourcePath, Encoding.UTF8);
        var (meta, body) = ParseFrontmatter(text);
        int n = number ?? GetNextChapterNumber(bookId);
        string title = meta.TryGetValue("title", out var t) && !string.IsNullOrWhiteSpace(t)
            ? t
            : Path.GetFileNameWithoutExtension(sourcePath);
        var chapter = new Chapter
        {
            Number = n,
            Title = title,
            Content = body.Trim(),
            Status = ParseStatus(meta.TryGetValue("status", out var s) ? s : null),
            Summary = meta.TryGetValue("summary", out var sm) ? sm : "",
            CreatedAt = JsonUtil.Now(),
            UpdatedAt = JsonUtil.Now(),
        };
        if (meta.TryGetValue("auditScore", out var score) && int.TryParse(score, out int sc))
            chapter.AuditScore = sc;
        return SaveChapter(bookId, chapter);
    }

    public string ExportBook(string bookId, string targetPath)
    {
        var book = _store.LoadBook(bookId);
        var sb = new StringBuilder();
        sb.AppendLine($"# {book?.Title ?? bookId}");
        sb.AppendLine();
        foreach (var info in ListChapters(bookId))
        {
            var ch = ReadChapter(bookId, info.Number);
            if (ch is null) continue;
            sb.AppendLine($"## {ch.Title}");
            sb.AppendLine();
            sb.AppendLine(ch.Content);
            sb.AppendLine();
        }
        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(targetPath, sb.ToString(), new UTF8Encoding(false));
        return targetPath;
    }

    // ---- 章节历史版本 ----

    public const int MaxSnapshotsPerChapter = 10;

    public string GetHistoryDir(string bookId, int number) =>
        Path.Combine(_store.GetBookDir(bookId), "history", $"ch{number:000}");

    /// <summary>列出章节历史版本（最新在前）。</summary>
    public List<ChapterSnapshot> ListSnapshots(string bookId, int number)
    {
        var result = new List<ChapterSnapshot>();
        if (number <= 0) return result;
        var dir = GetHistoryDir(bookId, number);
        if (!Directory.Exists(dir)) return result;
        var entries = new List<(string Path, ChapterSnapshot Snapshot)>();
        foreach (var path in Directory.GetFiles(dir, "*.md"))
        {
            var snapshot = ReadSnapshotFile(path, number);
            if (snapshot is not null) entries.Add((path, snapshot));
        }
        entries.Sort((a, b) =>
        {
            int byTime = File.GetLastWriteTimeUtc(b.Path).CompareTo(File.GetLastWriteTimeUtc(a.Path));
            return byTime != 0 ? byTime : string.CompareOrdinal(b.Snapshot.FileName, a.Snapshot.FileName);
        });
        foreach (var entry in entries) result.Add(entry.Snapshot);
        return result;
    }

    public Chapter? ReadSnapshot(string bookId, int number, string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        var path = Path.Combine(GetHistoryDir(bookId, number), fileName);
        if (!File.Exists(path)) return null;
        return ReadChapterFile(path, number);
    }

    /// <summary>把章节恢复为指定历史版本；当前内容会先被保存为新的快照。</summary>
    public bool RestoreSnapshot(string bookId, int number, string fileName)
    {
        var snapshot = ReadSnapshot(bookId, number, fileName);
        if (snapshot is null) return false;
        snapshot.Number = number;
        SaveChapter(bookId, snapshot);
        return true;
    }

    void SnapshotExisting(string bookId, int number, string path)
    {
        try
        {
            var dir = GetHistoryDir(bookId, number);
            Directory.CreateDirectory(dir);
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            string target = Path.Combine(dir, stamp + ".md");
            int n = 1;
            // 使用 '~' 后缀，保证同一毫秒内多次保存时名称顺序仍然正确（'~' 的 ASCII 大于 '.'）。
            while (File.Exists(target)) target = Path.Combine(dir, stamp + "~" + (n++).ToString(CultureInfo.InvariantCulture) + ".md");
            File.Copy(path, target);
            PruneSnapshots(dir);
        }
        catch { /* 快照失败不影响正常保存 */ }
    }

    static void PruneSnapshots(string dir)
    {
        try
        {
            var files = new List<string>(Directory.GetFiles(dir, "*.md"));
            if (files.Count <= MaxSnapshotsPerChapter) return;
            files.Sort((a, b) =>
            {
                int byTime = File.GetLastWriteTimeUtc(a).CompareTo(File.GetLastWriteTimeUtc(b));
                return byTime != 0 ? byTime : string.CompareOrdinal(a, b);
            });
            for (int i = 0; i < files.Count - MaxSnapshotsPerChapter; i++)
                File.Delete(files[i]);
        }
        catch { /* 忽略清理失败 */ }
    }

    ChapterSnapshot? ReadSnapshotFile(string path, int number)
    {
        try
        {
            string text = File.ReadAllText(path, Encoding.UTF8);
            var (meta, body) = ParseFrontmatter(text);
            var info = new FileInfo(path);
            string title = meta.TryGetValue("title", out var t) && !string.IsNullOrWhiteSpace(t) ? t : $"第{number}章";
            string content = body.Trim();
            string preview = content.Replace("\r", " ").Replace("\n", " ").Trim();
            if (preview.Length > 48) preview = preview.Substring(0, 48) + "…";
            return new ChapterSnapshot
            {
                ChapterNumber = number,
                FileName = info.Name,
                SavedAt = meta.TryGetValue("updatedAt", out var u) && !string.IsNullOrWhiteSpace(u)
                    ? u
                    : info.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                Title = title,
                WordCount = Chapter.CountWords(content),
                Preview = preview.Length == 0 ? "（空白正文）" : preview,
                FileSize = info.Length,
            };
        }
        catch { return null; }
    }

    // ---- 导出 ----

    /// <summary>把作品导出为 Markdown 或 TXT 文本。</summary>
    public string ExportBookText(string bookId, string format)
    {
        var book = _store.LoadBook(bookId);
        string title = string.IsNullOrWhiteSpace(book?.Title) ? bookId : book!.Title;
        string premise = (book?.Premise ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        bool txt = string.Equals(format, "txt", StringComparison.OrdinalIgnoreCase);
        var sb = new StringBuilder();
        if (txt)
        {
            sb.AppendLine(title);
            if (premise.Length > 0)
            {
                sb.AppendLine();
                sb.AppendLine(premise);
            }
            sb.AppendLine();
            foreach (var info in ListChapters(bookId))
            {
                var ch = ReadChapter(bookId, info.Number);
                if (ch is null) continue;
                sb.AppendLine(FormatChapterHeading(ch.Number, ch.Title));
                sb.AppendLine();
                sb.AppendLine(ch.Content);
                sb.AppendLine();
            }
        }
        else
        {
            sb.AppendLine($"# {title}");
            sb.AppendLine();
            if (premise.Length > 0)
            {
                sb.AppendLine($"> {premise}");
                sb.AppendLine();
            }
            foreach (var info in ListChapters(bookId))
            {
                var ch = ReadChapter(bookId, info.Number);
                if (ch is null) continue;
                sb.AppendLine($"## {FormatChapterHeading(ch.Number, ch.Title)}");
                sb.AppendLine();
                sb.AppendLine(ch.Content);
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }

    /// <summary>格式化章节标题，标题本身已带「第 N 章」前缀时不重复拼接。</summary>
    public static string FormatChapterHeading(int number, string? title)
    {
        string t = (title ?? "").Trim();
        if (t.Length == 0) return $"第{number}章";
        string prefix = $"第{number}章";
        if (t.StartsWith(prefix, StringComparison.Ordinal)) return t;
        return $"{prefix} {t}";
    }

    public string ExportBookAs(string bookId, string targetPath, string format)
    {
        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(targetPath, ExportBookText(bookId, format), new UTF8Encoding(false));
        return targetPath;
    }

    public string SerializeChapter(Chapter chapter)
    {
        var sb = new StringBuilder();
        sb.AppendLine("---");
        sb.AppendLine($"title: {Quote(chapter.Title)}");
        sb.AppendLine($"status: {chapter.Status.ToString().ToLowerInvariant()}");
        if (chapter.AuditScore.HasValue) sb.AppendLine($"auditScore: {chapter.AuditScore.Value}");
        sb.AppendLine($"summary: {Quote(chapter.Summary)}");
        sb.AppendLine($"createdAt: {Quote(chapter.CreatedAt)}");
        sb.AppendLine($"updatedAt: {Quote(chapter.UpdatedAt)}");
        sb.AppendLine("---");
        sb.AppendLine();
        sb.Append(chapter.Content ?? "");
        return sb.ToString();
    }

    Chapter ReadChapterFile(string path, int number)
    {
        string text = File.ReadAllText(path, Encoding.UTF8);
        var (meta, body) = ParseFrontmatter(text);
        var chapter = new Chapter
        {
            Number = number,
            Title = meta.TryGetValue("title", out var t) && !string.IsNullOrWhiteSpace(t) ? t : $"第{number}章",
            Content = body.Trim(),
            Status = ParseStatus(meta.TryGetValue("status", out var s) ? s : null),
            Summary = meta.TryGetValue("summary", out var sm) ? sm : "",
            CreatedAt = meta.TryGetValue("createdAt", out var c) ? c : "",
            UpdatedAt = meta.TryGetValue("updatedAt", out var u) ? u : "",
        };
        if (meta.TryGetValue("auditScore", out var score) && int.TryParse(score, out int sc))
            chapter.AuditScore = sc;
        return chapter;
    }

    static ChapterStatus ParseStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return ChapterStatus.Draft;
        return Enum.TryParse<ChapterStatus>(value, true, out var status) ? status : ChapterStatus.Draft;
    }

    static bool TryParseNumber(string fileName, out int number)
    {
        number = 0;
        if (!fileName.StartsWith("ch", StringComparison.OrdinalIgnoreCase)) return false;
        if (!fileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return false;
        string digits = fileName.Substring(2, fileName.Length - 5);
        return int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out number) && number > 0;
    }

    public static (Dictionary<string, string> Meta, string Body) ParseFrontmatter(string text)
    {
        var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(text)) return (meta, "");
        string normalized = text.Replace("\r\n", "\n");
        if (!normalized.StartsWith("---\n", StringComparison.Ordinal)) return (meta, text);

        int pos = 4;
        while (pos < normalized.Length)
        {
            int lineEnd = normalized.IndexOf('\n', pos);
            if (lineEnd < 0) lineEnd = normalized.Length;
            string line = normalized.Substring(pos, lineEnd - pos);
            if (line.Trim() == "---")
            {
                string body = lineEnd < normalized.Length ? normalized.Substring(lineEnd + 1) : "";
                return (meta, body.TrimStart('\n'));
            }
            int colon = line.IndexOf(':');
            if (colon > 0)
            {
                string key = line.Substring(0, colon).Trim();
                string val = line.Substring(colon + 1).Trim();
                meta[key] = Unquote(val);
            }
            pos = lineEnd + 1;
        }
        return (meta, text);
    }

    static string Quote(string? value)
    {
        string s = (value ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");
        return "\"" + s + "\"";
    }

    static string Unquote(string value)
    {
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            string inner = value.Substring(1, value.Length - 2);
            return inner.Replace("\\\"", "\"").Replace("\\\\", "\\");
        }
        if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'')
            return value.Substring(1, value.Length - 2);
        return value;
    }
}

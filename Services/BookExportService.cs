using System;
using System.Globalization;
using System.IO;

namespace NovelAgent.Services;

/// <summary>一次导出的结果：作品标题、生成的文件路径与格式。</summary>
public sealed record BookExportResult(string BookTitle, string FilePath, string Format);

/// <summary>作品导出：生成文件名并把整部作品写成 Markdown / TXT。</summary>
public sealed class BookExportService
{
    readonly BookWorkspaceStore _store;
    readonly ChapterFileService _chapters;
    readonly StudioOptions _options;

    public BookExportService(BookWorkspaceStore store, ChapterFileService chapters, StudioOptions options)
    {
        _store = store;
        _chapters = chapters;
        _options = options;
    }

    public string ExportDir => _options.ExportDir;

    /// <summary>导出指定作品；作品不存在时返回 null。</summary>
    public BookExportResult? Export(string bookId, string format)
    {
        if (string.IsNullOrWhiteSpace(bookId)) return null;
        var book = _store.LoadBook(bookId);
        if (book is null) return null;
        string dir = ExportDir;
        Directory.CreateDirectory(dir);
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string path = Path.Combine(dir, SafeFileName(book.Title) + "-" + stamp + "." + format);
        _chapters.ExportBookAs(bookId, path, format);
        return new BookExportResult(book.Title, path, format);
    }

    public static string SafeFileName(string? name)
    {
        string s = string.IsNullOrWhiteSpace(name) ? "novel" : name.Trim();
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        if (s.Length > 60) s = s.Substring(0, 60);
        return s.Length == 0 ? "novel" : s;
    }
}

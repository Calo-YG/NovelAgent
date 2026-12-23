using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NovelAgent.Models;

namespace NovelAgent.Services;

public sealed class BookWorkspaceStore
{
    public const string OutlineFile = "outline.md";
    public const string WorldSettingFile = "world_setting.md";
    public const string CharactersFile = "characters.md";
    public const string CharacterArcsFile = "character_arcs.md";
    public const string BookRulesFile = "book_rules.md";
    public const string StyleGuideFile = "style_guide.md";
    public const string DeconstructionFile = "deconstruction.md";
    public const string ChapterSummariesFile = "chapter_summaries.md";

    public string BooksRoot { get; private set; }

    public BookWorkspaceStore(string? root = null)
    {
        BooksRoot = Path.GetFullPath(root ?? AppPaths.BooksDir);
        Directory.CreateDirectory(BooksRoot);
    }

    /// <summary>直接切换作品根目录（不迁移旧作品，仅用于启动时应用已保存的配置）。</summary>
    public void SetRoot(string root)
    {
        if (string.IsNullOrWhiteSpace(root)) return;
        string full = Path.GetFullPath(root.Trim());
        Directory.CreateDirectory(full);
        BooksRoot = full;
    }

    /// <summary>更改作品根目录并把现有作品迁移过去；失败时回滚，保持原目录不变。</summary>
    public bool TryChangeRoot(string? newRoot, out string normalizedRoot, out string error)
    {
        normalizedRoot = BooksRoot;
        error = "";
        string raw = (newRoot ?? "").Trim().Trim('"');
        if (raw.Length == 0)
        {
            error = "根目录不能为空。";
            return false;
        }

        string full;
        try { full = Path.GetFullPath(raw); }
        catch (Exception ex)
        {
            error = "路径无效：" + ex.Message;
            return false;
        }

        string trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.IsNullOrWhiteSpace(Path.GetFileName(trimmed)))
        {
            error = "请选择具体的文件夹，不要直接使用磁盘根目录。";
            return false;
        }
        if (string.Equals(full, BooksRoot, StringComparison.OrdinalIgnoreCase))
        {
            normalizedRoot = full;
            return true;
        }

        try
        {
            Directory.CreateDirectory(full);
            string probe = Path.Combine(full, ".write-test-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch (Exception ex)
        {
            error = "无法写入该目录：" + ex.Message;
            return false;
        }

        var moved = new List<(string From, string To)>();
        try
        {
            if (Directory.Exists(BooksRoot))
            {
                foreach (var dir in Directory.GetDirectories(BooksRoot))
                {
                    string name = Path.GetFileName(dir);
                    string dest = Path.Combine(full, name);
                    if (Directory.Exists(dest) || File.Exists(dest))
                    {
                        error = $"目标目录中已存在同名文件夹「{name}」，请更换目录或先处理冲突。";
                        RollbackMoves(moved);
                        return false;
                    }
                    MoveDirectory(dir, dest);
                    moved.Add((dir, dest));
                }
            }
        }
        catch (Exception ex)
        {
            error = "迁移现有作品失败：" + ex.Message;
            RollbackMoves(moved);
            return false;
        }

        BooksRoot = full;
        normalizedRoot = full;
        return true;
    }

    static void RollbackMoves(List<(string From, string To)> moved)
    {
        for (int i = moved.Count - 1; i >= 0; i--)
        {
            try { MoveDirectory(moved[i].To, moved[i].From); } catch { }
        }
    }

    static void MoveDirectory(string source, string dest)
    {
        try
        {
            Directory.Move(source, dest);
        }
        catch (IOException)
        {
            CopyDirectory(source, dest);
            Directory.Delete(source, true);
        }
    }

    static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), overwrite: false);
        foreach (var dir in Directory.GetDirectories(source))
            CopyDirectory(dir, Path.Combine(dest, Path.GetFileName(dir)));
    }

    public string GetBookDir(string bookId) => Path.Combine(BooksRoot, bookId);
    public string GetChaptersDir(string bookId) => Path.Combine(GetBookDir(bookId), "chapters");
    public string GetAuditsDir(string bookId) => Path.Combine(GetBookDir(bookId), "audits");
    public string GetMemoryDir(string bookId) => Path.Combine(GetBookDir(bookId), "memory");
    public string GetBookFile(string bookId) => Path.Combine(GetBookDir(bookId), "book.json");
    public string GetChatFile(string bookId) => Path.Combine(GetBookDir(bookId), "chat.json");
    public string GetDocPath(string bookId, string fileName) => Path.Combine(GetBookDir(bookId), fileName);

    public bool BookExists(string bookId) =>
        !string.IsNullOrWhiteSpace(bookId) && File.Exists(GetBookFile(bookId));

    public List<Book> ListBooks()
    {
        var result = new List<Book>();
        if (!Directory.Exists(BooksRoot)) return result;
        foreach (var dir in Directory.GetDirectories(BooksRoot))
        {
            var book = JsonUtil.ReadFile<Book>(Path.Combine(dir, "book.json"));
            if (book is null || string.IsNullOrWhiteSpace(book.Id)) continue;
            BotCatalog.Normalize(book);
            result.Add(book);
        }
        result.Sort((a, b) => string.CompareOrdinal(b.UpdatedAt, a.UpdatedAt));
        return result;
    }

    public Book? LoadBook(string bookId)
    {
        if (string.IsNullOrWhiteSpace(bookId)) return null;
        var book = JsonUtil.ReadFile<Book>(GetBookFile(bookId));
        if (book is not null) BotCatalog.Normalize(book);
        return book;
    }

    public void SaveBook(Book book)
    {
        book.UpdatedAt = JsonUtil.Now();
        Directory.CreateDirectory(GetBookDir(book.Id));
        JsonUtil.WriteFile(GetBookFile(book.Id), book);
    }

    public Book CreateBook(Book book)
    {
        if (string.IsNullOrWhiteSpace(book.Id)) book.Id = JsonUtil.NewId("book");
        if (string.IsNullOrWhiteSpace(book.CreatedAt)) book.CreatedAt = JsonUtil.Now();
        book.UpdatedAt = JsonUtil.Now();
        BotCatalog.Normalize(book);

        Directory.CreateDirectory(GetBookDir(book.Id));
        Directory.CreateDirectory(GetChaptersDir(book.Id));
        Directory.CreateDirectory(GetAuditsDir(book.Id));
        Directory.CreateDirectory(GetMemoryDir(book.Id));

        JsonUtil.WriteFile(GetBookFile(book.Id), book);

        WriteDocIfMissing(book.Id, OutlineFile, $"# 《{book.Title}》大纲\n\n## 核心设定\n\n{book.Premise}\n\n## 分卷规划\n\n");
        WriteDocIfMissing(book.Id, WorldSettingFile, $"# 《{book.Title}》世界观设定\n\n");
        WriteDocIfMissing(book.Id, CharactersFile, "# 人物设定\n\n");
        WriteDocIfMissing(book.Id, CharacterArcsFile, "# 人物成长弧线\n\n");
        WriteDocIfMissing(book.Id, BookRulesFile, DefaultBookRules(book.Title));
        WriteDocIfMissing(book.Id, StyleGuideFile, "# 文风指南\n\n");
        WriteDocIfMissing(book.Id, ChapterSummariesFile, "# 章节摘要\n\n");

        WriteMemoryIfMissing(book.Id, "characters.json", new List<CharacterProfile>());
        WriteMemoryIfMissing(book.Id, "states.json", new List<CharacterState>());
        WriteMemoryIfMissing(book.Id, "arcs.json", new List<CharacterArc>());
        WriteMemoryIfMissing(book.Id, "growth.json", new List<CharacterGrowthRecord>());
        WriteMemoryIfMissing(book.Id, "memory.json", new List<MemoryEntry>());
        WriteMemoryIfMissing(book.Id, "foreshadowing.json", new List<Foreshadowing>());
        WriteMemoryIfMissing(book.Id, "subplots.json", new List<Subplot>());
        WriteMemoryIfMissing(book.Id, "timeline.json", new List<TimelineEvent>());
        WriteMemoryIfMissing(book.Id, "summaries.json", new List<ChapterSummary>());

        return book;
    }

    public void DeleteBook(string bookId)
    {
        var dir = GetBookDir(bookId);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    public string ReadDoc(string bookId, string fileName)
    {
        var path = GetDocPath(bookId, fileName);
        return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "";
    }

    public void WriteDoc(string bookId, string fileName, string content)
    {
        var path = GetDocPath(bookId, fileName);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, content ?? "", new UTF8Encoding(false));
    }

    void WriteDocIfMissing(string bookId, string fileName, string content)
    {
        var path = GetDocPath(bookId, fileName);
        if (!File.Exists(path)) WriteDoc(bookId, fileName, content);
    }

    void WriteMemoryIfMissing<T>(string bookId, string fileName, T value)
    {
        var path = Path.Combine(GetMemoryDir(bookId), fileName);
        if (!File.Exists(path)) JsonUtil.WriteFile(path, value);
    }

    public string ReadOutline(string bookId) => ReadDoc(bookId, OutlineFile);
    public void SaveOutline(string bookId, string content) => WriteDoc(bookId, OutlineFile, content);
    public string ReadWorldSetting(string bookId) => ReadDoc(bookId, WorldSettingFile);
    public void SaveWorldSetting(string bookId, string content) => WriteDoc(bookId, WorldSettingFile, content);
    public string ReadCharacters(string bookId) => ReadDoc(bookId, CharactersFile);
    public void SaveCharacters(string bookId, string content) => WriteDoc(bookId, CharactersFile, content);
    public string ReadCharacterArcs(string bookId) => ReadDoc(bookId, CharacterArcsFile);
    public void SaveCharacterArcs(string bookId, string content) => WriteDoc(bookId, CharacterArcsFile, content);
    public string ReadBookRules(string bookId) => ReadDoc(bookId, BookRulesFile);
    public void SaveBookRules(string bookId, string content) => WriteDoc(bookId, BookRulesFile, content);
    public string ReadStyleGuide(string bookId) => ReadDoc(bookId, StyleGuideFile);
    public void SaveStyleGuide(string bookId, string content) => WriteDoc(bookId, StyleGuideFile, content);

    public string GetStyleTrainingFile(string bookId) => Path.Combine(GetBookDir(bookId), "style", "training.json");

    public StyleTrainingSummary? ReadStyleTraining(string bookId)
    {
        if (string.IsNullOrWhiteSpace(bookId)) return null;
        return JsonUtil.ReadFile<StyleTrainingSummary>(GetStyleTrainingFile(bookId));
    }

    public void SaveStyleTraining(string bookId, StyleTrainingSummary summary)
    {
        if (string.IsNullOrWhiteSpace(bookId) || summary is null) return;
        string path = GetStyleTrainingFile(bookId);
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        JsonUtil.WriteFile(path, summary);
    }

    public string ReadDeconstruction(string bookId) => ReadDoc(bookId, DeconstructionFile);
    public void SaveDeconstruction(string bookId, string content) => WriteDoc(bookId, DeconstructionFile, content);

    public string GetDeconstructionSummaryFile(string bookId) => Path.Combine(GetBookDir(bookId), "deconstruction", "summary.json");

    public DeconstructionSummary? ReadDeconstructionSummary(string bookId)
    {
        if (string.IsNullOrWhiteSpace(bookId)) return null;
        return JsonUtil.ReadFile<DeconstructionSummary>(GetDeconstructionSummaryFile(bookId));
    }

    public void SaveDeconstructionSummary(string bookId, DeconstructionSummary summary)
    {
        if (string.IsNullOrWhiteSpace(bookId) || summary is null) return;
        string path = GetDeconstructionSummaryFile(bookId);
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        JsonUtil.WriteFile(path, summary);
    }
    public string ReadChapterSummaries(string bookId) => ReadDoc(bookId, ChapterSummariesFile);
    public void SaveChapterSummaries(string bookId, string content) => WriteDoc(bookId, ChapterSummariesFile, content);

    public AuditResult? ReadAudit(string bookId, int chapterNumber)
    {
        var path = Path.Combine(GetAuditsDir(bookId), $"ch{chapterNumber:000}.json");
        return JsonUtil.ReadFile<AuditResult>(path);
    }

    public void SaveAudit(string bookId, AuditResult audit)
    {
        var path = Path.Combine(GetAuditsDir(bookId), $"ch{audit.ChapterNumber:000}.json");
        JsonUtil.WriteFile(path, audit);
    }

    public void DeleteAudit(string bookId, int chapterNumber)
    {
        var path = Path.Combine(GetAuditsDir(bookId), $"ch{chapterNumber:000}.json");
        if (File.Exists(path)) File.Delete(path);
    }

    public ChatSession LoadChat(string bookId)
    {
        var session = JsonUtil.ReadFile<ChatSession>(GetChatFile(bookId));
        if (session is null) return new ChatSession { BookId = bookId };
        session.BookId = bookId;
        session.Messages ??= new List<ChatMessage>();
        return session;
    }

    public void SaveChat(string bookId, ChatSession session)
    {
        session.BookId = bookId;
        session.UpdatedAt = JsonUtil.Now();
        JsonUtil.WriteFile(GetChatFile(bookId), session);
    }

    public static string DefaultBookRules(string title) =>
        $"""
        # 本书规则：{title}

        ## 禁忌
        - 主角不得无理由降智
        - 不得出现现代网络流行语（除非题材允许）

        ## 高疲劳词
        - 震撼
        - 惊骇
        - 恐惧
        - 颤抖

        ## 额外审校维度
        - 力量体系一致性：战力/境界描写不得前后矛盾
        - 角色成长节奏：主角突破间隔不少于 3 章

        ## 写手特别指令
        - 战斗场面优先感官描写，禁止数值报告
        """;
}

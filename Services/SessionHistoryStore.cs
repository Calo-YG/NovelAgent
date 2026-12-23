using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NovelAgent.Models;

namespace NovelAgent.Services;

/// <summary>会话历史持久化：每个会话保存为 sessions 目录下的独立 JSON 文件。</summary>
public sealed class SessionHistoryStore
{
    readonly string _dir;

    public SessionHistoryStore(string? dir = null)
    {
        _dir = dir ?? AppPaths.SessionsDir;
    }

    public string Dir => _dir;

    public List<ChatSessionRecord> List()
    {
        var list = new List<ChatSessionRecord>();
        if (!Directory.Exists(_dir)) return list;
        foreach (var file in Directory.EnumerateFiles(_dir, "*.json"))
        {
            var s = JsonUtil.ReadFile<ChatSessionRecord>(file);
            if (s is null || string.IsNullOrWhiteSpace(s.Id)) continue;
            s.Messages ??= new List<ChatLine>();
            list.Add(s);
        }
        return list.OrderByDescending(s => s.UpdatedAt, StringComparer.Ordinal).ToList();
    }

    public ChatSessionRecord? Load(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var s = JsonUtil.ReadFile<ChatSessionRecord>(PathFor(id));
        if (s is not null) s.Messages ??= new List<ChatLine>();
        return s;
    }

    public void Save(ChatSessionRecord session)
    {
        if (session is null || string.IsNullOrWhiteSpace(session.Id)) return;
        try { JsonUtil.WriteFile(PathFor(session.Id), session); } catch { }
    }

    public void Delete(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        try
        {
            var path = PathFor(id);
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }

    public void DeleteForBook(string bookId)
    {
        if (string.IsNullOrWhiteSpace(bookId)) return;
        foreach (var s in List())
        {
            if (string.Equals(s.BookId, bookId, StringComparison.Ordinal)) Delete(s.Id);
        }
    }

    string PathFor(string id) => Path.Combine(_dir, Path.GetFileName(id) + ".json");
}

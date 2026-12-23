using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NovelAgent.Models;

namespace NovelAgent.Services;

public sealed class SkillRegistry
{
    readonly string _builtInDir;
    readonly string _userDir;
    readonly BookWorkspaceStore _store;
    List<SkillDefinition> _skills = new();

    public SkillRegistry(BookWorkspaceStore store, string? builtInDir = null, string? userDir = null)
    {
        _store = store;
        _builtInDir = builtInDir ?? AppPaths.BuiltInSkillsDir;
        _userDir = userDir ?? AppPaths.UserSkillsDir;
        Reload();
    }

    public IReadOnlyList<SkillDefinition> Skills => _skills;

    /// <summary>用户自定义技能保存目录。</summary>
    public string UserSkillsDir => _userDir;

    /// <summary>把用户输入规范化成可用于文件夹与路由的技能标识；无效时返回空字符串。</summary>
    public static string NormalizeSkillId(string? name)
    {
        string raw = (name ?? "").Trim();
        var sb = new StringBuilder();
        foreach (char c in raw)
        {
            if (char.IsWhiteSpace(c))
            {
                if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
                continue;
            }
            if (char.IsLetterOrDigit(c) || c is '-' or '_' or '.') sb.Append(c);
        }
        string s = sb.ToString().Trim('-', '.');
        if (s.Length == 0) return "";
        if (s.Length > 60) s = s.Substring(0, 60).Trim('-', '.');
        return s;
    }

    /// <summary>生成自定义 SKILL.md 的完整内容（含 frontmatter 元数据与指令正文）。</summary>
    public static string BuildSkillDocument(
        string name,
        string title,
        string? description,
        string? version,
        string? category,
        IEnumerable<string>? tags,
        string? body,
        string? allowedTools = null,
        string? model = null)
    {
        static string Clean(string? s) => (s ?? "").Trim().Replace("\r", " ").Replace("\n", " ");

        var sb = new StringBuilder();
        sb.AppendLine("---");
        sb.AppendLine("name: " + Clean(name));
        sb.AppendLine("title: " + Clean(title));
        sb.AppendLine("description: " + Clean(description));
        sb.AppendLine("version: " + (string.IsNullOrWhiteSpace(version) ? "1.0.0" : Clean(version)));
        sb.AppendLine("category: " + (string.IsNullOrWhiteSpace(category) ? "custom" : Clean(category)));
        var tagList = (tags ?? Array.Empty<string>())
            .Select(t => Clean(t))
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (tagList.Count > 0) sb.AppendLine("tags: [" + string.Join(", ", tagList) + "]");
        if (!string.IsNullOrWhiteSpace(allowedTools)) sb.AppendLine("allowed-tools: " + Clean(allowedTools));
        if (!string.IsNullOrWhiteSpace(model)) sb.AppendLine("model: " + Clean(model));
        sb.AppendLine("---");
        sb.AppendLine();
        sb.Append((body ?? "").Trim());
        return sb.ToString();
    }

    public void Reload()
    {
        var list = new List<SkillDefinition>();
        LoadFrom(_builtInDir, SkillSource.BuiltIn, list);
        LoadFrom(_userDir, SkillSource.User, list);
        _skills = Dedupe(list);
    }

    public List<SkillDefinition> List(string? bookId = null)
    {
        var list = new List<SkillDefinition>(_skills);
        if (!string.IsNullOrWhiteSpace(bookId))
        {
            var projectDir = Path.Combine(_store.GetBookDir(bookId), "skills");
            LoadFrom(projectDir, SkillSource.Project, list);
        }
        return Dedupe(list);
    }

    public SkillDefinition? Get(string name, string? bookId = null)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var list = List(bookId);
        for (int i = 0; i < list.Count; i++)
            if (string.Equals(list[i].Name, name, StringComparison.OrdinalIgnoreCase))
                return list[i];
        return null;
    }

    public SkillDefinition SaveUserSkill(string name, string content)
    {
        string safe = SanitizeName(name);
        string dir = Path.Combine(_userDir, safe);
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "SKILL.md");
        File.WriteAllText(path, content ?? "", new UTF8Encoding(false));
        Reload();
        return ParseSkill(path, content ?? "", SkillSource.User) ?? new SkillDefinition { Name = safe, Title = safe, Source = SkillSource.User };
    }

    public bool DeleteUserSkill(string name)
    {
        string safe = SanitizeName(name);
        string dir = Path.Combine(_userDir, safe);
        if (!Directory.Exists(dir)) return false;
        Directory.Delete(dir, true);
        Reload();
        return true;
    }

    public static string BuildSkillPrompt(SkillDefinition skill)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"### 技能：{skill.Title}（{skill.Name}）");
        if (!string.IsNullOrWhiteSpace(skill.Description)) sb.AppendLine(skill.Description);
        sb.AppendLine();
        sb.AppendLine(skill.Body);
        return sb.ToString();
    }

    static List<SkillDefinition> Dedupe(List<SkillDefinition> list)
    {
        var map = new Dictionary<string, SkillDefinition>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (var skill in list)
        {
            if (string.IsNullOrWhiteSpace(skill.Name)) continue;
            if (!map.ContainsKey(skill.Name)) order.Add(skill.Name);
            map[skill.Name] = skill;
        }
        var result = new List<SkillDefinition>(order.Count);
        foreach (var key in order) result.Add(map[key]);
        return result;
    }

    static void LoadFrom(string dir, SkillSource source, List<SkillDefinition> target)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;

        foreach (var sub in Directory.GetDirectories(dir))
        {
            string path = Path.Combine(sub, "SKILL.md");
            if (!File.Exists(path)) continue;
            var skill = ParseSkill(path, File.ReadAllText(path, Encoding.UTF8), source);
            if (skill is not null) target.Add(skill);
        }

        foreach (var file in Directory.GetFiles(dir, "*.md"))
        {
            var skill = ParseSkill(file, File.ReadAllText(file, Encoding.UTF8), source);
            if (skill is not null) target.Add(skill);
        }
    }

    public static SkillDefinition? ParseSkill(string path, string text, SkillSource source)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var (meta, body) = ParseFrontmatter(text);
        string fallbackName = Path.GetFileName(Path.GetDirectoryName(path) ?? "") ?? "";
        if (string.IsNullOrWhiteSpace(fallbackName)) fallbackName = Path.GetFileNameWithoutExtension(path);

        var skill = new SkillDefinition
        {
            Name = meta.TryGetValue("name", out var name) && !string.IsNullOrWhiteSpace(name) ? name : fallbackName,
            Title = meta.TryGetValue("title", out var title) && !string.IsNullOrWhiteSpace(title) ? title : fallbackName,
            Description = meta.TryGetValue("description", out var desc) ? desc : "",
            Version = meta.TryGetValue("version", out var ver) && !string.IsNullOrWhiteSpace(ver) ? ver : "1.0.0",
            Category = meta.TryGetValue("category", out var cat) && !string.IsNullOrWhiteSpace(cat) ? cat : "general",
            Body = body.Trim(),
            FilePath = path,
            Source = source,
        };
        if (meta.TryGetValue("tags", out var tags)) skill.Tags = ParseList(tags);
        if (meta.TryGetValue("allowed-tools", out var tools)) skill.AllowedTools = tools;
        if (meta.TryGetValue("model", out var model)) skill.Model = model;
        return skill;
    }

    static List<string> ParseList(string value)
    {
        var list = new List<string>();
        string s = value.Trim();
        if (s.StartsWith("[", StringComparison.Ordinal) && s.EndsWith("]", StringComparison.Ordinal))
            s = s.Substring(1, s.Length - 2);
        foreach (var part in s.Split(','))
        {
            string item = part.Trim().Trim('"', '\'');
            if (item.Length > 0) list.Add(item);
        }
        return list;
    }

    static (Dictionary<string, string> Meta, string Body) ParseFrontmatter(string text)
    {
        var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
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
                return (meta, body);
            }
            int colon = line.IndexOf(':');
            if (colon > 0)
            {
                string key = line.Substring(0, colon).Trim();
                string val = line.Substring(colon + 1).Trim();
                if (val.Length >= 2 && ((val[0] == '"' && val[^1] == '"') || (val[0] == '\'' && val[^1] == '\'')))
                    val = val.Substring(1, val.Length - 2);
                meta[key] = val;
            }
            pos = lineEnd + 1;
        }
        return (meta, text);
    }

    static string SanitizeName(string name)
    {
        var sb = new StringBuilder();
        foreach (char c in name ?? "")
        {
            if (char.IsLetterOrDigit(c) || c is '-' or '_' or '.') sb.Append(c);
        }
        string s = sb.ToString();
        return s.Length == 0 ? "skill" : s;
    }
}

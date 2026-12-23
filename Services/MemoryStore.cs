using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NovelAgent.Models;

namespace NovelAgent.Services;

/// <summary>
/// 长篇记忆库：统一读写 memory/ 目录下的 JSON 文件，
/// 生成供写手/审校使用的上下文，并把记忆抽取结果写回。
/// </summary>
public sealed class MemoryStore
{
    readonly BookWorkspaceStore _store;
    readonly AppConfigStore _config;

    public MemoryStore(BookWorkspaceStore store, AppConfigStore config)
    {
        _store = store;
        _config = config;
    }

    bool SelfGrowthEnabled => _config.Config.CharacterSelfGrowth;

    string Dir(string bookId) => _store.GetMemoryDir(bookId);
    string PathOf(string bookId, string file) => System.IO.Path.Combine(Dir(bookId), file);

    T LoadList<T>(string bookId, string file) where T : new()
    {
        var value = JsonUtil.ReadFile<T>(PathOf(bookId, file));
        return value ?? new T();
    }

    void SaveList<T>(string bookId, string file, T value) => JsonUtil.WriteFile(PathOf(bookId, file), value);

    public MemoryBundle Load(string bookId) => new()
    {
        Characters = LoadList<List<CharacterProfile>>(bookId, "characters.json"),
        CharacterStates = LoadList<List<CharacterState>>(bookId, "states.json"),
        Arcs = LoadList<List<CharacterArc>>(bookId, "arcs.json"),
        CharacterGrowth = LoadList<List<CharacterGrowthRecord>>(bookId, "growth.json"),
        Memories = LoadList<List<MemoryEntry>>(bookId, "memory.json"),
        Foreshadowing = LoadList<List<Foreshadowing>>(bookId, "foreshadowing.json"),
        Subplots = LoadList<List<Subplot>>(bookId, "subplots.json"),
        Timeline = LoadList<List<TimelineEvent>>(bookId, "timeline.json"),
        Summaries = LoadList<List<ChapterSummary>>(bookId, "summaries.json"),
    };

    public void SaveCharacters(string bookId, List<CharacterProfile> list) => SaveList(bookId, "characters.json", list);
    public void SaveStates(string bookId, List<CharacterState> list) => SaveList(bookId, "states.json", list);
    public void SaveArcs(string bookId, List<CharacterArc> list) => SaveList(bookId, "arcs.json", list);
    public void SaveGrowth(string bookId, List<CharacterGrowthRecord> list) => SaveList(bookId, "growth.json", list);
    public void SaveMemories(string bookId, List<MemoryEntry> list) => SaveList(bookId, "memory.json", list);
    public void SaveForeshadowing(string bookId, List<Foreshadowing> list) => SaveList(bookId, "foreshadowing.json", list);
    public void SaveSubplots(string bookId, List<Subplot> list) => SaveList(bookId, "subplots.json", list);
    public void SaveTimeline(string bookId, List<TimelineEvent> list) => SaveList(bookId, "timeline.json", list);
    public void SaveSummaries(string bookId, List<ChapterSummary> list) => SaveList(bookId, "summaries.json", list);

    /// <summary>删除或重写章节后，清理该章关联的摘要、记忆、时间线、状态与成长记录。</summary>
    public void RemoveChapterData(string bookId, int chapterNumber)
    {
        if (chapterNumber <= 0) return;
        var bundle = Load(bookId);
        if (bundle.Summaries.RemoveAll(s => s.ChapterNumber == chapterNumber) > 0)
            SaveSummaries(bookId, bundle.Summaries);
        if (bundle.Memories.RemoveAll(m => m.ChapterNumber == chapterNumber) > 0)
            SaveMemories(bookId, bundle.Memories);
        if (bundle.Timeline.RemoveAll(t => t.ChapterNumber == chapterNumber) > 0)
            SaveTimeline(bookId, bundle.Timeline);
        if (bundle.CharacterStates.RemoveAll(s => s.ChapterNumber == chapterNumber) > 0)
            SaveStates(bookId, bundle.CharacterStates);
        if (bundle.CharacterGrowth.RemoveAll(g => g.ChapterNumber == chapterNumber) > 0)
            SaveGrowth(bookId, bundle.CharacterGrowth);
    }

    public string BuildContext(string bookId, int maxChapter = 0)
    {
        var bundle = Load(bookId);
        var sb = new StringBuilder();

        if (SelfGrowthEnabled)
        {
            AppendCharacterProfiles(sb, bundle.Characters);
            AppendCharacterGrowth(sb, bundle.CharacterGrowth);
        }
        AppendStates(sb, bundle.CharacterStates);
        AppendArcs(sb, bundle.Arcs);
        AppendForeshadowing(sb, bundle.Foreshadowing);
        AppendSubplots(sb, bundle.Subplots);
        AppendTimeline(sb, bundle.Timeline, maxChapter);
        AppendSummaries(sb, bundle.Summaries, maxChapter);
        AppendKeyMemories(sb, bundle.Memories);

        return sb.Length == 0 ? "（暂无长篇记忆）" : sb.ToString().Trim();
    }

    public void ApplyExtraction(string bookId, int chapterNumber, string chapterTitle, MemoryExtractionResult r)
    {
        if (r is null) return;
        var bundle = Load(bookId);
        string now = JsonUtil.Now();

        // 章节摘要
        var summary = new ChapterSummary
        {
            ChapterNumber = chapterNumber,
            Title = chapterTitle,
            Summary = r.Summary?.Summary ?? "",
            KeyEvents = r.Summary?.KeyEvents ?? new(),
            Characters = r.Summary?.Characters ?? new(),
            Foreshadowing = r.Summary?.Foreshadowing ?? new(),
            EndingHook = r.Summary?.EndingHook ?? "",
            CreatedAt = now,
        };
        bundle.Summaries.RemoveAll(s => s.ChapterNumber == chapterNumber);
        bundle.Summaries.Add(summary);
        bundle.Summaries.Sort((a, b) => a.ChapterNumber.CompareTo(b.ChapterNumber));

        // 人物当前状态（同名覆盖，保留最新）
        foreach (var s in r.CharacterStates ?? new())
        {
            if (string.IsNullOrWhiteSpace(s.CharacterName)) continue;
            bundle.CharacterStates.RemoveAll(x => x.CharacterName == s.CharacterName);
            bundle.CharacterStates.Add(new CharacterState
            {
                CharacterId = FindCharacterId(bundle, s.CharacterName),
                CharacterName = s.CharacterName,
                ChapterNumber = chapterNumber,
                Location = s.Location ?? "",
                PhysicalState = s.PhysicalState ?? "",
                MentalState = s.MentalState ?? "",
                PowerLevel = s.PowerLevel ?? "",
                Possessions = s.Possessions ?? "",
                Relationships = s.Relationships ?? "",
                Notes = s.Notes ?? "",
                UpdatedAt = now,
            });
        }

        // 弧线里程碑
        foreach (var m in r.ArcMilestones ?? new())
        {
            if (string.IsNullOrWhiteSpace(m.CharacterName)) continue;
            var arc = FindOrCreateArc(bundle, m.CharacterName);
            arc.Milestones.RemoveAll(x => x.ChapterNumber == chapterNumber);
            arc.Milestones.Add(new ArcMilestone { ChapterNumber = chapterNumber, Event = m.Event ?? "", Change = m.Change ?? "" });
            arc.Milestones.Sort((a, b) => a.ChapterNumber.CompareTo(b.ChapterNumber));
            arc.UpdatedAt = now;
            if (!string.IsNullOrWhiteSpace(m.Change)) arc.CurrentState = m.Change;
        }

        // 人物自生长（按 人物+章节+维度 去重，并同步回人物设定）
        if (SelfGrowthEnabled)
        foreach (var g in r.CharacterGrowth ?? new())
        {
            if (string.IsNullOrWhiteSpace(g.CharacterName)) continue;
            string name = g.CharacterName.Trim();
            int growthChapter = g.ChapterNumber.HasValue && g.ChapterNumber.Value > 0 ? g.ChapterNumber.Value : chapterNumber;
            var type = ParseGrowthType(g.Type);
            string before = (g.Before ?? "").Trim();
            string after = (g.After ?? "").Trim();
            if (before.Length == 0 && after.Length == 0) continue;
            if (bundle.CharacterGrowth.Exists(x => x.CharacterName == name && x.ChapterNumber == growthChapter && x.Type == type && x.After == after)) continue;
            bundle.CharacterGrowth.Add(new CharacterGrowthRecord
            {
                Id = JsonUtil.NewId("gro"),
                CharacterId = FindCharacterId(bundle, name),
                CharacterName = name,
                ChapterNumber = growthChapter,
                Type = type,
                Before = before,
                After = after,
                Evidence = (g.Evidence ?? "").Trim(),
                Trigger = (g.Trigger ?? "").Trim(),
                Importance = g.Importance.HasValue ? Math.Clamp(g.Importance.Value, 1, 5) : 3,
                CreatedAt = now,
            });
            ApplyGrowthToProfile(bundle, name, type, after, now);
        }
        bundle.CharacterGrowth.Sort((a, b) => a.ChapterNumber.CompareTo(b.ChapterNumber));

        // 普通记忆（追加，去重）
        foreach (var m in r.Memories ?? new())
        {
            if (string.IsNullOrWhiteSpace(m.Title)) continue;
            if (bundle.Memories.Exists(x => x.Title == m.Title && x.ChapterNumber == chapterNumber)) continue;
            bundle.Memories.Add(new MemoryEntry
            {
                Id = JsonUtil.NewId("mem"),
                Type = ParseMemoryType(m.Type),
                Title = m.Title,
                Content = m.Content ?? "",
                ChapterNumber = chapterNumber,
                Importance = ParseImportance(m.Importance),
                Tags = m.Tags ?? new(),
                Characters = m.Characters ?? new(),
                CreatedAt = now,
            });
        }

        // 伏笔（plant 追加，resolve 回收，hint 推进）
        foreach (var f in r.Foreshadowing ?? new())
        {
            if (string.IsNullOrWhiteSpace(f.Title)) continue;
            string action = (f.Action ?? "plant").ToLowerInvariant();
            if (action == "resolve")
            {
                var existing = bundle.Foreshadowing.Find(x => x.Title == f.Title && x.Status != ForeshadowingStatus.Resolved);
                if (existing is not null)
                {
                    existing.Status = ForeshadowingStatus.Resolved;
                    existing.ResolvedChapter = chapterNumber;
                    existing.Payoff = f.Payoff ?? "";
                    existing.UpdatedAt = now;
                    continue;
                }
            }
            var planted = bundle.Foreshadowing.Find(x => x.Title == f.Title);
            if (planted is not null)
            {
                planted.Status = ForeshadowingStatus.Hinted;
                planted.Notes = (f.Description ?? "").Trim();
                planted.UpdatedAt = now;
                continue;
            }
            bundle.Foreshadowing.Add(new Foreshadowing
            {
                Id = JsonUtil.NewId("fs"),
                Title = f.Title,
                Description = f.Description ?? "",
                PlantedChapter = chapterNumber,
                Status = ForeshadowingStatus.Planted,
                Payoff = f.Payoff ?? "",
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        // 支线
        foreach (var sp in r.Subplots ?? new())
        {
            if (string.IsNullOrWhiteSpace(sp.Title)) continue;
            string action = (sp.Action ?? "advance").ToLowerInvariant();
            var existing = bundle.Subplots.Find(x => x.Title == sp.Title);
            if (existing is not null)
            {
                existing.Progress = sp.Description ?? "";
                existing.LastTouchedChapter = chapterNumber;
                existing.UpdatedAt = now;
                if (action == "resolve")
                {
                    existing.Status = SubplotStatus.Resolved;
                    existing.EndChapter = chapterNumber;
                }
                else if (existing.Status != SubplotStatus.Resolved)
                {
                    existing.Status = SubplotStatus.Active;
                }
                continue;
            }
            bundle.Subplots.Add(new Subplot
            {
                Id = JsonUtil.NewId("sub"),
                Title = sp.Title,
                Description = sp.Description ?? "",
                Line = NormalizeLine(sp.Line),
                Status = action == "resolve" ? SubplotStatus.Resolved : SubplotStatus.Active,
                StartChapter = chapterNumber,
                EndChapter = action == "resolve" ? chapterNumber : null,
                LastTouchedChapter = chapterNumber,
                Characters = sp.Characters ?? new(),
                Progress = sp.Description ?? "",
                UpdatedAt = now,
            });
        }

        // 时间线
        foreach (var t in r.Timeline ?? new())
        {
            if (string.IsNullOrWhiteSpace(t.Title)) continue;
            bundle.Timeline.Add(new TimelineEvent
            {
                Id = JsonUtil.NewId("tl"),
                ChapterNumber = chapterNumber,
                Time = t.Time ?? "",
                Title = t.Title,
                Description = t.Description ?? "",
                Location = t.Location ?? "",
                Characters = t.Characters ?? new(),
                CreatedAt = now,
            });
        }
        bundle.Timeline.Sort((a, b) => a.ChapterNumber.CompareTo(b.ChapterNumber));

        SaveBundle(bookId, bundle);
    }

    public List<ConsistencyIssue> CheckConsistency(string bookId)
    {
        var issues = new List<ConsistencyIssue>();
        var bundle = Load(bookId);
        var profiles = new Dictionary<string, CharacterProfile>(StringComparer.Ordinal);
        foreach (var p in bundle.Characters)
        {
            profiles[p.Name] = p;
            foreach (var a in p.Aliases) if (!profiles.ContainsKey(a)) profiles[a] = p;
        }

        // 出现在状态里但从未设定的人物
        foreach (var s in bundle.CharacterStates)
        {
            if (string.IsNullOrWhiteSpace(s.CharacterName)) continue;
            if (!profiles.ContainsKey(s.CharacterName))
                issues.Add(new ConsistencyIssue
                {
                    Type = "未设定人物",
                    Severity = AuditSeverity.Minor,
                    Description = $"人物「{s.CharacterName}」出现在状态中，但人物设定里没有对应条目。",
                    Suggestion = "在人物设定中补全该角色，或修正姓名拼写。",
                });
        }

        // 已离世但仍在出场的人物
        foreach (var p in bundle.Characters)
        {
            if (p.Status != CharacterStatus.Deceased) continue;
            var state = bundle.CharacterStates.Find(s => s.CharacterName == p.Name);
            if (state is not null)
                issues.Add(new ConsistencyIssue
                {
                    Type = "人物状态冲突",
                    Severity = AuditSeverity.Major,
                    Description = $"人物「{p.Name}」设定为离世，但仍有出场状态记录。",
                    Suggestion = "确认是否写错章节，或将其状态改为在世/失踪。",
                    ChapterNumber = state.ChapterNumber,
                });
        }

        // 人物成长缺少文本依据
        foreach (var g in bundle.CharacterGrowth)
        {
            if (!string.IsNullOrWhiteSpace(g.Evidence) || !string.IsNullOrWhiteSpace(g.Trigger)) continue;
            issues.Add(new ConsistencyIssue
            {
                Type = "人物成长缺少依据",
                Severity = AuditSeverity.Minor,
                Description = $"人物「{g.CharacterName}」在第 {g.ChapterNumber} 章的{_growthTypeText(g.Type)}变化缺少剧情依据。",
                Suggestion = "补充触发事件或正文依据，或将该变化改为渐进铺垫。",
                ChapterNumber = g.ChapterNumber,
            });
        }

        // 久未回收的伏笔
        int latestChapter = 0;
        foreach (var s in bundle.Summaries) if (s.ChapterNumber > latestChapter) latestChapter = s.ChapterNumber;
        foreach (var f in bundle.Foreshadowing)
        {
            if (f.Status == ForeshadowingStatus.Resolved || f.Status == ForeshadowingStatus.Abandoned) continue;
            if (latestChapter - f.PlantedChapter >= 20)
                issues.Add(new ConsistencyIssue
                {
                    Type = "伏笔长期未回收",
                    Severity = AuditSeverity.Minor,
                    Description = $"伏笔「{f.Title}」自第 {f.PlantedChapter} 章埋设后已超过 20 章未回收。",
                    Suggestion = "安排回收，或标记为放弃。",
                    ChapterNumber = f.PlantedChapter,
                });
        }

        // 停滞的支线
        foreach (var sp in bundle.Subplots)
        {
            if (sp.Status != SubplotStatus.Active) continue;
            if (latestChapter - sp.LastTouchedChapter >= 10)
                issues.Add(new ConsistencyIssue
                {
                    Type = "支线停滞",
                    Severity = AuditSeverity.Minor,
                    Description = $"支线「{sp.Title}」已 {latestChapter - sp.LastTouchedChapter} 章没有进展。",
                    Suggestion = "在后续章节中推进或暂时冻结该支线。",
                    ChapterNumber = sp.LastTouchedChapter,
                });
        }

        return issues;
    }

    void SaveBundle(string bookId, MemoryBundle bundle)
    {
        SaveCharacters(bookId, bundle.Characters);
        SaveStates(bookId, bundle.CharacterStates);
        SaveArcs(bookId, bundle.Arcs);
        SaveGrowth(bookId, bundle.CharacterGrowth);
        SaveMemories(bookId, bundle.Memories);
        SaveForeshadowing(bookId, bundle.Foreshadowing);
        SaveSubplots(bookId, bundle.Subplots);
        SaveTimeline(bookId, bundle.Timeline);
        SaveSummaries(bookId, bundle.Summaries);
    }

    static string FindCharacterId(MemoryBundle bundle, string name)
    {
        foreach (var p in bundle.Characters)
        {
            if (p.Name == name) return p.Id;
            foreach (var a in p.Aliases) if (a == name) return p.Id;
        }
        return "";
    }

    static CharacterArc FindOrCreateArc(MemoryBundle bundle, string name)
    {
        var arc = bundle.Arcs.Find(a => a.CharacterName == name);
        if (arc is not null) return arc;
        arc = new CharacterArc
        {
            CharacterId = FindCharacterId(bundle, name),
            CharacterName = name,
            Type = ArcType.Growth,
            UpdatedAt = JsonUtil.Now(),
        };
        bundle.Arcs.Add(arc);
        return arc;
    }

    static GrowthType ParseGrowthType(string? value) => (value ?? "").Trim().ToLowerInvariant() switch
    {
        "speech" => GrowthType.Speech,
        "behavior" => GrowthType.Behavior,
        "relationship" => GrowthType.Relationship,
        "worldview" => GrowthType.Worldview,
        _ => GrowthType.Personality,
    };

    static string _growthTypeText(GrowthType type) => type switch
    {
        GrowthType.Speech => "说话方式",
        GrowthType.Behavior => "行为模式",
        GrowthType.Relationship => "人物关系",
        GrowthType.Worldview => "世界观认知",
        _ => "性格",
    };

    static CharacterProfile FindOrCreateProfile(MemoryBundle bundle, string name, string now)
    {
        var profile = bundle.Characters.Find(p => p.Name == name || p.Aliases.Contains(name));
        if (profile is not null) return profile;
        profile = new CharacterProfile
        {
            Id = JsonUtil.NewId("char"),
            Name = name,
            Role = CharacterRole.Supporting,
            CreatedAt = now,
            UpdatedAt = now,
        };
        bundle.Characters.Add(profile);
        return profile;
    }

    static void ApplyGrowthToProfile(MemoryBundle bundle, string name, GrowthType type, string after, string now)
    {
        if (string.IsNullOrWhiteSpace(after)) return;
        var profile = FindOrCreateProfile(bundle, name, now);
        switch (type)
        {
            case GrowthType.Personality:
                profile.Personality = after;
                foreach (var trait in SplitTraits(after))
                    if (!profile.Traits.Contains(trait)) profile.Traits.Add(trait);
                if (profile.Traits.Count > 8) profile.Traits.RemoveRange(8, profile.Traits.Count - 8);
                break;
            case GrowthType.Speech:
                profile.SpeechStyle = after;
                if (string.IsNullOrWhiteSpace(profile.Voice.Tone)) profile.Voice.Tone = after;
                break;
            case GrowthType.Behavior:
                if (!profile.BehaviorPatterns.Contains(after)) profile.BehaviorPatterns.Add(after);
                if (profile.BehaviorPatterns.Count > 8) profile.BehaviorPatterns.RemoveRange(8, profile.BehaviorPatterns.Count - 8);
                break;
            case GrowthType.Relationship:
                profile.Relationships = after;
                break;
            case GrowthType.Worldview:
                profile.GrowthDirection = after;
                break;
        }
        profile.UpdatedAt = now;
    }

    static List<string> SplitTraits(string text)
    {
        var parts = text.Split(new[] { '、', '，', ',', '；', ';', '/', '|', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var list = new List<string>();
        foreach (var p in parts)
        {
            string t = p.Trim().TrimEnd('。', '！', '!');
            if (t.Length == 0 || t.Length > 16) continue;
            if (!list.Contains(t)) list.Add(t);
        }
        return list;
    }

    static MemoryType ParseMemoryType(string? value) => (value ?? "").Trim().ToLowerInvariant() switch
    {
        "plot" => MemoryType.Plot,
        "character" => MemoryType.Character,
        "world" => MemoryType.World,
        "relationship" => MemoryType.Relationship,
        "item" => MemoryType.Item,
        "secret" => MemoryType.Secret,
        _ => MemoryType.Other,
    };

    static MemoryImportance ParseImportance(string? value) => (value ?? "").Trim().ToLowerInvariant() switch
    {
        "low" => MemoryImportance.Low,
        "high" => MemoryImportance.High,
        "critical" => MemoryImportance.Critical,
        _ => MemoryImportance.Normal,
    };

    static string NormalizeLine(string? line)
    {
        string s = (line ?? "A").Trim().ToUpperInvariant();
        return s is "A" or "B" or "C" ? s : "A";
    }

    static void AppendCharacterProfiles(StringBuilder sb, List<CharacterProfile> profiles)
    {
        if (profiles.Count == 0) return;
        sb.AppendLine("## 人物性格与行为（自生长基准）");
        foreach (var p in profiles)
        {
            var parts = new List<string>();
            if (p.Traits.Count > 0) parts.Add("性格标签=" + string.Join("/", p.Traits));
            if (!string.IsNullOrWhiteSpace(p.Personality)) parts.Add("性格=" + p.Personality);
            string voice = p.Voice.IsEmpty ? p.SpeechStyle : p.Voice.Summary();
            if (!string.IsNullOrWhiteSpace(voice)) parts.Add("说话方式=" + voice);
            if (!string.IsNullOrWhiteSpace(p.SpeechStyle) && !p.Voice.IsEmpty) parts.Add("说话风格=" + p.SpeechStyle);
            if (p.BehaviorPatterns.Count > 0) parts.Add("行为模式=" + string.Join("；", p.BehaviorPatterns));
            if (!string.IsNullOrWhiteSpace(p.GrowthDirection)) parts.Add("成长方向=" + p.GrowthDirection);
            if (parts.Count == 0) continue;
            sb.AppendLine("- " + p.Name + "：" + string.Join("；", parts));
        }
        sb.AppendLine();
    }

    static void AppendCharacterGrowth(StringBuilder sb, List<CharacterGrowthRecord> records)
    {
        if (records.Count == 0) return;
        var recent = new List<CharacterGrowthRecord>(records);
        recent.Sort((a, b) => b.ChapterNumber.CompareTo(a.ChapterNumber));
        sb.AppendLine("## 人物成长轨迹（最近）");
        int shown = 0;
        foreach (var g in recent)
        {
            var line = new StringBuilder();
            line.Append($"- 第 {g.ChapterNumber} 章 {g.CharacterName}（{_growthTypeText(g.Type)}）：");
            if (!string.IsNullOrWhiteSpace(g.Before)) line.Append($"{g.Before} → ");
            line.Append(g.After);
            if (!string.IsNullOrWhiteSpace(g.Trigger)) line.Append($"；触发：{g.Trigger}");
            if (!string.IsNullOrWhiteSpace(g.Evidence)) line.Append($"；依据：{g.Evidence}");
            sb.AppendLine(line.ToString());
            if (++shown >= 12) break;
        }
        sb.AppendLine();
    }

    static void AppendStates(StringBuilder sb, List<CharacterState> states)
    {
        if (states.Count == 0) return;
        sb.AppendLine("## 人物当前状态");
        foreach (var s in states)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(s.Location)) parts.Add("位置=" + s.Location);
            if (!string.IsNullOrWhiteSpace(s.PhysicalState)) parts.Add("身体=" + s.PhysicalState);
            if (!string.IsNullOrWhiteSpace(s.MentalState)) parts.Add("心理=" + s.MentalState);
            if (!string.IsNullOrWhiteSpace(s.PowerLevel)) parts.Add("实力=" + s.PowerLevel);
            if (!string.IsNullOrWhiteSpace(s.Possessions)) parts.Add("持有=" + s.Possessions);
            if (!string.IsNullOrWhiteSpace(s.Relationships)) parts.Add("关系=" + s.Relationships);
            sb.AppendLine("- " + s.CharacterName + "：" + string.Join("；", parts));
        }
        sb.AppendLine();
    }

    static void AppendArcs(StringBuilder sb, List<CharacterArc> arcs)
    {
        if (arcs.Count == 0) return;
        sb.AppendLine("## 人物弧线");
        foreach (var a in arcs)
            sb.AppendLine($"- {a.CharacterName}（{a.Type}）进度 {a.Progress}%：当前 {a.CurrentState}，目标 {a.TargetState}");
        sb.AppendLine();
    }

    static void AppendForeshadowing(StringBuilder sb, List<Foreshadowing> list)
    {
        var open = list.FindAll(f => f.Status != ForeshadowingStatus.Resolved && f.Status != ForeshadowingStatus.Abandoned);
        if (open.Count == 0) return;
        sb.AppendLine("## 未回收伏笔");
        foreach (var f in open)
            sb.AppendLine($"- {f.Title}（第 {f.PlantedChapter} 章埋设，{f.Status}）：{f.Description}");
        sb.AppendLine();
    }

    static void AppendSubplots(StringBuilder sb, List<Subplot> list)
    {
        if (list.Count == 0) return;
        sb.AppendLine("## 支线");
        foreach (var sp in list)
            sb.AppendLine($"- [{sp.Line}线] {sp.Title}（{sp.Status}，最近第 {sp.LastTouchedChapter} 章）：{sp.Progress}");
        sb.AppendLine();
    }

    static void AppendTimeline(StringBuilder sb, List<TimelineEvent> list, int maxChapter)
    {
        if (list.Count == 0) return;
        var recent = new List<TimelineEvent>(list);
        recent.Sort((a, b) => b.ChapterNumber.CompareTo(a.ChapterNumber));
        sb.AppendLine("## 时间线（最近）");
        int shown = 0;
        foreach (var t in recent)
        {
            if (maxChapter > 0 && t.ChapterNumber > maxChapter) continue;
            sb.AppendLine($"- 第 {t.ChapterNumber} 章 {t.Time}：{t.Title}（{t.Location}）");
            if (++shown >= 10) break;
        }
        sb.AppendLine();
    }

    static void AppendSummaries(StringBuilder sb, List<ChapterSummary> list, int maxChapter)
    {
        if (list.Count == 0) return;
        var recent = new List<ChapterSummary>(list);
        recent.Sort((a, b) => b.ChapterNumber.CompareTo(a.ChapterNumber));
        sb.AppendLine("## 章节摘要");
        int shown = 0;
        foreach (var s in recent)
        {
            if (maxChapter > 0 && s.ChapterNumber > maxChapter) continue;
            sb.AppendLine($"- 第 {s.ChapterNumber} 章《{s.Title}》：{s.Summary}");
            if (!string.IsNullOrWhiteSpace(s.EndingHook)) sb.AppendLine($"  章末钩子：{s.EndingHook}");
            if (++shown >= 5) break;
        }
        sb.AppendLine();
    }

    static void AppendKeyMemories(StringBuilder sb, List<MemoryEntry> list)
    {
        var key = list.FindAll(m => m.Importance >= MemoryImportance.High);
        if (key.Count == 0) return;
        sb.AppendLine("## 关键记忆");
        foreach (var m in key)
            sb.AppendLine($"- [{m.Importance}] {m.Title}：{m.Content}");
        sb.AppendLine();
    }
}

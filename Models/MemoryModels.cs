using System;
using System.Collections.Generic;

namespace NovelAgent.Models;

public enum MemoryType
{
    Plot,
    Character,
    World,
    Relationship,
    Item,
    Secret,
    Other,
}

public enum MemoryImportance
{
    Low,
    Normal,
    High,
    Critical,
}

public sealed class MemoryEntry
{
    public string Id { get; set; } = "";
    public MemoryType Type { get; set; } = MemoryType.Plot;
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public int ChapterNumber { get; set; }
    public MemoryImportance Importance { get; set; } = MemoryImportance.Normal;
    public List<string> Tags { get; set; } = new();
    public List<string> Characters { get; set; } = new();
    public string CreatedAt { get; set; } = "";
}

public enum ForeshadowingStatus
{
    Planted,
    Hinted,
    PartiallyResolved,
    Resolved,
    Abandoned,
}

public sealed class Foreshadowing
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public int PlantedChapter { get; set; }
    public int? ResolvedChapter { get; set; }
    public ForeshadowingStatus Status { get; set; } = ForeshadowingStatus.Planted;
    public string Payoff { get; set; } = "";
    public string Notes { get; set; } = "";
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
}

public enum SubplotStatus
{
    Active,
    Paused,
    Resolved,
    Abandoned,
}

public sealed class Subplot
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Line { get; set; } = "A";
    public SubplotStatus Status { get; set; } = SubplotStatus.Active;
    public int StartChapter { get; set; }
    public int? EndChapter { get; set; }
    public int LastTouchedChapter { get; set; }
    public List<string> Characters { get; set; } = new();
    public string Progress { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
}

public sealed class TimelineEvent
{
    public string Id { get; set; } = "";
    public int ChapterNumber { get; set; }
    public string Time { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Location { get; set; } = "";
    public List<string> Characters { get; set; } = new();
    public string CreatedAt { get; set; } = "";
}

public sealed class ChapterSummary
{
    public int ChapterNumber { get; set; }
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<string> KeyEvents { get; set; } = new();
    public List<string> Characters { get; set; } = new();
    public List<string> Foreshadowing { get; set; } = new();
    public string EndingHook { get; set; } = "";
    public string CreatedAt { get; set; } = "";
}

public sealed class MemoryBundle
{
    public List<CharacterProfile> Characters { get; set; } = new();
    public List<CharacterState> CharacterStates { get; set; } = new();
    public List<CharacterArc> Arcs { get; set; } = new();
    public List<CharacterGrowthRecord> CharacterGrowth { get; set; } = new();
    public List<MemoryEntry> Memories { get; set; } = new();
    public List<Foreshadowing> Foreshadowing { get; set; } = new();
    public List<Subplot> Subplots { get; set; } = new();
    public List<TimelineEvent> Timeline { get; set; } = new();
    public List<ChapterSummary> Summaries { get; set; } = new();
}

public sealed class ConsistencyIssue
{
    public string Type { get; set; } = "";
    public AuditSeverity Severity { get; set; } = AuditSeverity.Minor;
    public string Description { get; set; } = "";
    public string Suggestion { get; set; } = "";
    public int? ChapterNumber { get; set; }
}

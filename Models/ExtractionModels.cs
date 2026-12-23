using System.Collections.Generic;

namespace NovelAgent.Models;

/// <summary>
/// 记忆抽取智能体（MemoryAgent）输出 JSON 的强类型载体，
/// 字段与 PromptTemplates.MemoryExtractionPrompt 中约定的结构一一对应。
/// </summary>
public sealed class MemoryExtractionResult
{
    public ExtractSummary Summary { get; set; } = new();
    public List<ExtractState> CharacterStates { get; set; } = new();
    public List<ExtractMilestone> ArcMilestones { get; set; } = new();
    public List<ExtractCharacterGrowth> CharacterGrowth { get; set; } = new();
    public List<ExtractMemory> Memories { get; set; } = new();
    public List<ExtractForeshadowing> Foreshadowing { get; set; } = new();
    public List<ExtractSubplot> Subplots { get; set; } = new();
    public List<ExtractTimeline> Timeline { get; set; } = new();
}

public sealed class ExtractSummary
{
    public string Summary { get; set; } = "";
    public List<string> KeyEvents { get; set; } = new();
    public List<string> Characters { get; set; } = new();
    public List<string> Foreshadowing { get; set; } = new();
    public string EndingHook { get; set; } = "";
}

public sealed class ExtractState
{
    public string CharacterName { get; set; } = "";
    public string Location { get; set; } = "";
    public string PhysicalState { get; set; } = "";
    public string MentalState { get; set; } = "";
    public string PowerLevel { get; set; } = "";
    public string Possessions { get; set; } = "";
    public string Relationships { get; set; } = "";
    public string Notes { get; set; } = "";
}

public sealed class ExtractMilestone
{
    public string CharacterName { get; set; } = "";
    public string Event { get; set; } = "";
    public string Change { get; set; } = "";
}

public sealed class ExtractCharacterGrowth
{
    public string CharacterName { get; set; } = "";
    public int? ChapterNumber { get; set; }
    public string Type { get; set; } = "personality";
    public string Before { get; set; } = "";
    public string After { get; set; } = "";
    public string Evidence { get; set; } = "";
    public string Trigger { get; set; } = "";
    public int? Importance { get; set; }
}

public sealed class ExtractMemory
{
    public string Type { get; set; } = "other";
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public string Importance { get; set; } = "normal";
    public List<string> Characters { get; set; } = new();
    public List<string> Tags { get; set; } = new();
}

public sealed class ExtractForeshadowing
{
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Action { get; set; } = "plant";
    public string Payoff { get; set; } = "";
}

public sealed class ExtractSubplot
{
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Line { get; set; } = "A";
    public string Action { get; set; } = "advance";
    public List<string> Characters { get; set; } = new();
}

public sealed class ExtractTimeline
{
    public string Time { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Location { get; set; } = "";
    public List<string> Characters { get; set; } = new();
}

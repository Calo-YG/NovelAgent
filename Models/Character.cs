using System;
using System.Collections.Generic;

namespace NovelAgent.Models;

public enum CharacterRole
{
    Protagonist,
    Antagonist,
    Supporting,
    Minor,
}

public enum CharacterStatus
{
    Active,
    Inactive,
    Deceased,
    Missing,
}

/// <summary>人物说话方式画像：决定台词辨识度的语气、节奏、用词与口癖。</summary>
public sealed class CharacterVoice
{
    public string Tone { get; set; } = "";
    public string Pace { get; set; } = "";
    public string Vocabulary { get; set; } = "";
    public string SentenceStyle { get; set; } = "";
    public string SilenceStyle { get; set; } = "";
    public List<string> Catchphrases { get; set; } = new();
    public List<string> VerbalTics { get; set; } = new();
    public List<string> DialogueSamples { get; set; } = new();

    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(Tone) && string.IsNullOrWhiteSpace(Pace) && string.IsNullOrWhiteSpace(Vocabulary)
        && string.IsNullOrWhiteSpace(SentenceStyle) && string.IsNullOrWhiteSpace(SilenceStyle)
        && Catchphrases.Count == 0 && VerbalTics.Count == 0 && DialogueSamples.Count == 0;

    public string Summary()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(Tone)) parts.Add("语气" + Tone);
        if (!string.IsNullOrWhiteSpace(Pace)) parts.Add("节奏" + Pace);
        if (!string.IsNullOrWhiteSpace(Vocabulary)) parts.Add("用词" + Vocabulary);
        if (!string.IsNullOrWhiteSpace(SentenceStyle)) parts.Add("句式" + SentenceStyle);
        if (Catchphrases.Count > 0) parts.Add("口头禅「" + string.Join("」「", Catchphrases) + "」");
        if (VerbalTics.Count > 0) parts.Add("口癖" + string.Join("/", VerbalTics));
        if (!string.IsNullOrWhiteSpace(SilenceStyle)) parts.Add("沉默时" + SilenceStyle);
        return string.Join("；", parts);
    }
}

public sealed class CharacterProfile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Aliases { get; set; } = new();
    public CharacterRole Role { get; set; } = CharacterRole.Supporting;
    public string Description { get; set; } = "";
    public string Personality { get; set; } = "";
    public List<string> Traits { get; set; } = new();
    public string Motivation { get; set; } = "";
    public string Background { get; set; } = "";
    public string SpeechStyle { get; set; } = "";
    public CharacterVoice Voice { get; set; } = new();
    public List<string> BehaviorPatterns { get; set; } = new();
    public string Relationships { get; set; } = "";
    public string GrowthDirection { get; set; } = "";
    public CharacterStatus Status { get; set; } = CharacterStatus.Active;
    public string FirstAppearance { get; set; } = "";
    public List<string> Tags { get; set; } = new();
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
}

public sealed class CharacterState
{
    public string CharacterId { get; set; } = "";
    public string CharacterName { get; set; } = "";
    public int ChapterNumber { get; set; }
    public string Location { get; set; } = "";
    public string PhysicalState { get; set; } = "";
    public string MentalState { get; set; } = "";
    public string PowerLevel { get; set; } = "";
    public string Possessions { get; set; } = "";
    public string Relationships { get; set; } = "";
    public string Notes { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
}

public enum ArcType
{
    Growth,
    Fall,
    Redemption,
    Flat,
    Corruption,
    Transformation,
}

public sealed class ArcMilestone
{
    public int ChapterNumber { get; set; }
    public string Event { get; set; } = "";
    public string Change { get; set; } = "";
}

public sealed class CharacterArc
{
    public string CharacterId { get; set; } = "";
    public string CharacterName { get; set; } = "";
    public ArcType Type { get; set; } = ArcType.Growth;
    public string Theme { get; set; } = "";
    public string StartState { get; set; } = "";
    public string TargetState { get; set; } = "";
    public string CurrentState { get; set; } = "";
    public int Progress { get; set; }
    public List<ArcMilestone> Milestones { get; set; } = new();
    public string UpdatedAt { get; set; } = "";
}

/// <summary>人物自生长的变化维度。</summary>
public enum GrowthType
{
    Personality,
    Speech,
    Behavior,
    Relationship,
    Worldview,
}

/// <summary>一次人物自生长事件：记录某章前后变化、触发事件与文本依据。</summary>
public sealed class CharacterGrowthRecord
{
    public string Id { get; set; } = "";
    public string CharacterId { get; set; } = "";
    public string CharacterName { get; set; } = "";
    public int ChapterNumber { get; set; }
    public GrowthType Type { get; set; } = GrowthType.Personality;
    public string Before { get; set; } = "";
    public string After { get; set; } = "";
    public string Evidence { get; set; } = "";
    public string Trigger { get; set; } = "";
    public int Importance { get; set; } = 3;
    public string CreatedAt { get; set; } = "";
}

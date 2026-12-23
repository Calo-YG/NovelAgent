using System.Collections.Generic;

namespace NovelAgent.Models;

public sealed class LanguageRule
{
    public string Bad { get; set; } = "";
    public string Good { get; set; } = "";
}

public sealed class GenreConfig
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> ChapterTypes { get; set; } = new();
    public List<string> ForbiddenPatterns { get; set; } = new();
    public List<string> FatiguedWords { get; set; } = new();
    public List<LanguageRule> LanguageRules { get; set; } = new();
    public List<string> AuditDimensions { get; set; } = new();
    public string WritingGuidance { get; set; } = "";
    public string WorldBuildingHints { get; set; } = "";
}

using System.Collections.Generic;

namespace NovelAgent.Models;

public enum SkillSource
{
    BuiltIn,
    User,
    Project,
}

public sealed class SkillDefinition
{
    public string Name { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Version { get; set; } = "1.0.0";
    public string Category { get; set; } = "general";
    public List<string> Tags { get; set; } = new();
    public string Body { get; set; } = "";
    public string FilePath { get; set; } = "";
    public SkillSource Source { get; set; }
    public string? AllowedTools { get; set; }
    public string? Model { get; set; }
}

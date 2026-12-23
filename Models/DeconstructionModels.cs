using System.Collections.Generic;

namespace NovelAgent.Models;

/// <summary>一次拆书分析的摘要信息，持久化在作品 deconstruction/summary.json。</summary>
public sealed class DeconstructionSummary
{
    public string DeconstructedAt { get; set; } = "";
    public string ReferenceTitle { get; set; } = "";
    public List<int> SourceChapters { get; set; } = new();
    public int SampleChars { get; set; }
    public int ReferenceChars { get; set; }
    public string Focus { get; set; } = "";
    public string Headline { get; set; } = "";
    public string Model { get; set; } = "";
}

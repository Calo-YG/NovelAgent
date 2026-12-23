using System.Collections.Generic;

namespace NovelAgent.Models;

/// <summary>一次文风训练的摘要记录，持久化在作品 style/training.json 中用于展示训练历史信息。</summary>
public sealed class StyleTrainingSummary
{
    public string TrainedAt { get; set; } = "";
    public List<int> SampleChapters { get; set; } = new();
    public int SampleChars { get; set; }
    public int ReferenceChars { get; set; }

    /// <summary>merge = 在现有文风指南上迭代；fresh = 用新样本重新生成。</summary>
    public string Mode { get; set; } = "merge";

    public string Directives { get; set; } = "";
    public string Headline { get; set; } = "";
    public string Model { get; set; } = "";
}

using System;
using System.Globalization;

namespace NovelAgent.Models;

/// <summary>一次大模型调用的 token 与费用统计。</summary>
public sealed class LlmUsage
{
    public long Input { get; set; }
    public long Output { get; set; }
    public long CacheRead { get; set; }
    public long CacheWrite { get; set; }
    public long Reasoning { get; set; }
    public long TotalTokens { get; set; }
    public double Cost { get; set; }
    public string Model { get; set; } = "";
    public string Role { get; set; } = "";

    public void Add(LlmUsage? other)
    {
        if (other is null) return;
        Input += other.Input;
        Output += other.Output;
        CacheRead += other.CacheRead;
        CacheWrite += other.CacheWrite;
        Reasoning += other.Reasoning;
        TotalTokens += other.TotalTokens;
        Cost += other.Cost;
    }

    public LlmUsage Clone() => (LlmUsage)MemberwiseClone();

    public string ShortText()
    {
        string text = $"输入 {Input} · 输出 {Output}";
        if (CacheRead > 0) text += $" · 缓存 {CacheRead}";
        if (Reasoning > 0) text += $" · 推理 {Reasoning}";
        if (Cost > 0) text += $" · ${Cost.ToString("0.####", CultureInfo.InvariantCulture)}";
        return text;
    }

    public string TotalText() => $"合计 {TotalTokens} tokens" + (Cost > 0 ? $" · ${Cost.ToString("0.####", CultureInfo.InvariantCulture)}" : "");
}

/// <summary>带思考过程与用量统计的补全结果。</summary>
public sealed class LlmCompletion
{
    public string Text { get; set; } = "";
    public string Thinking { get; set; } = "";
    public LlmUsage? Usage { get; set; }
}

/// <summary>图片生成结果（base64 数据与 MIME 类型）。</summary>
public sealed class LlmImageResult
{
    public bool Ok { get; init; }
    public string? DataBase64 { get; init; }
    public string? MimeType { get; init; }
    public string? Error { get; init; }
    public LlmUsage? Usage { get; init; }
}

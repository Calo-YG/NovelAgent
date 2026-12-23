using System.Collections.Generic;
using System.Text.Json.Serialization;
using NovelAgent.Models;

namespace NovelAgent.Services;

/// <summary>
/// System.Text.Json 源生成上下文：覆盖所有持久化与模型输出类型，
/// 使 Native AOT / 裁剪发布无需反射序列化。
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppConfig))]
[JsonSerializable(typeof(Book))]
[JsonSerializable(typeof(AuditResult))]
[JsonSerializable(typeof(ChatSession))]
[JsonSerializable(typeof(ChatSessionRecord))]
[JsonSerializable(typeof(WritingStats))]
[JsonSerializable(typeof(StyleTrainingSummary))]
[JsonSerializable(typeof(DeconstructionSummary))]
[JsonSerializable(typeof(MemoryBundle))]
[JsonSerializable(typeof(MemoryExtractionResult))]
[JsonSerializable(typeof(SkillPick))]
[JsonSerializable(typeof(CharacterProfile))]
[JsonSerializable(typeof(CharacterState))]
[JsonSerializable(typeof(CharacterArc))]
[JsonSerializable(typeof(CharacterGrowthRecord))]
[JsonSerializable(typeof(MemoryEntry))]
[JsonSerializable(typeof(Foreshadowing))]
[JsonSerializable(typeof(Subplot))]
[JsonSerializable(typeof(TimelineEvent))]
[JsonSerializable(typeof(ChapterSummary))]
[JsonSerializable(typeof(List<CharacterProfile>))]
[JsonSerializable(typeof(List<CharacterState>))]
[JsonSerializable(typeof(List<CharacterArc>))]
[JsonSerializable(typeof(List<CharacterGrowthRecord>))]
[JsonSerializable(typeof(List<MemoryEntry>))]
[JsonSerializable(typeof(List<Foreshadowing>))]
[JsonSerializable(typeof(List<Subplot>))]
[JsonSerializable(typeof(List<TimelineEvent>))]
[JsonSerializable(typeof(List<ChapterSummary>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(List<int>))]
[JsonSerializable(typeof(List<double>))]
internal partial class NovelJsonContext : JsonSerializerContext
{
}

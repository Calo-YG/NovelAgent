using System.Text.Json.Serialization;

namespace NovelAgent.Models;

/// <summary>
/// 一本书可拥有的创作 Bot：拥有独立名称、定位、人设指令与可选的模型配置，
/// 对话时以对应身份与系统提示词工作。
/// </summary>
public sealed class BotDefinition
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Emoji { get; set; } = "🤖";
    public string Role { get; set; } = "";
    public string Persona { get; set; } = "";

    /// <summary>指定模型配置档案 Id；留空则跟随全局当前模型。</summary>
    public string ModelProfileId { get; set; } = "";

    public bool Builtin { get; set; }
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";

    [JsonIgnore] public bool HasPersona => !string.IsNullOrWhiteSpace(Persona);
    [JsonIgnore] public bool HasModelOverride => !string.IsNullOrWhiteSpace(ModelProfileId);
    [JsonIgnore] public string DisplayName => string.IsNullOrWhiteSpace(Emoji) ? Name : Emoji + " " + Name;
}

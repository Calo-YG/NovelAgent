using NovelAgent.Models;

namespace NovelAgent.Components;

public partial class ModelProfileCard
{
    public StudioState App { get; set; } = null!;
    public LlmConfig Profile { get; set; } = null!;
}

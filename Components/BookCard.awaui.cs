using NovelAgent.Models;

namespace NovelAgent.Components;

public partial class BookCard
{
    public StudioState App { get; set; } = null!;
    public BookOverview Item { get; set; } = null!;
}

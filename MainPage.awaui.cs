using AwAUI.UI;
using NovelAgent.Components;

namespace NovelAgent;

public partial class MainPage
{
    readonly StudioState _state;

    public MainPage(StudioState state)
    {
        _state = state;
    }

    protected override void OnMount()
    {
        base.OnMount();
        _state.Attach(Root);
    }
}
using System.Collections.Generic;
using AwAUI.UI;
using NovelAgent.Models;

namespace NovelAgent.Components;

/// <summary>文风训练 / 拆书页面共用的「探索网络书籍」状态。</summary>
public sealed class WebBookExploreState
{
    public State<string> Query { get; } = new State<string>("");
    public State<List<WebBookCandidate>> Results { get; } = new State<List<WebBookCandidate>>(new List<WebBookCandidate>());
    public State<bool> Searching { get; } = new State<bool>(false);
    public State<bool> Loading { get; } = new State<bool>(false);
    public State<string> Status { get; } = new State<string>("");
    public State<string> ActiveId { get; } = new State<string>("");
    public State<string> LoadedSource { get; } = new State<string>("");
}

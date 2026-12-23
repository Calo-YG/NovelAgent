using NovelAgent.Models;

namespace NovelAgent.Components;

public partial class WebBookExplorePanel
{
    public StudioState App { get; set; } = null!;
    public WebBookExploreState Explore { get; set; } = null!;
    public bool ForStyle { get; set; }

    string HintText() => ForStyle
        ? "搜索公开版权书库并把正文节选载入「参考文本」，用于训练文风。留空可浏览热门书籍，支持中英文关键词。"
        : "搜索公开版权书库并把书名与正文节选载入参考内容，用于拆书。留空可浏览热门书籍，支持中英文关键词。";

    string SearchButtonText() => Explore.Searching.Value ? "搜索中…" : "搜索";

    bool SearchDisabled() => Explore.Searching.Value || Explore.Loading.Value;

    bool LoadDisabled() => Explore.Loading.Value || Explore.Searching.Value;

    string ActionText(WebBookCandidate b) => Explore.ActiveId.Value == b.Id ? "载入中…" : ForStyle ? "载入样本" : "载入文本";
}

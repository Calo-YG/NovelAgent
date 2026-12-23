using System.Collections.Generic;
using NovelAgent.Models;

namespace NovelAgent.Services;

/// <summary>章节状态筛选：规范筛选值、匹配规则、显示文案与指令参数解析。</summary>
public sealed class ChapterFilterService
{
    public const string All = "all";
    public const double ShortRatio = 0.85;
    public const double LongRatio = 1.15;

    public string Normalize(string? value)
    {
        string f = (value ?? All).Trim().ToLowerInvariant();
        return f is "draft" or "revised" or "approved" or "short" or "long" ? f : All;
    }

    public bool Matches(ChapterFileInfo chapter, string filter, int targetWords = 0) => filter switch
    {
        "draft" => chapter.Status == ChapterStatus.Draft,
        "revised" => chapter.Status == ChapterStatus.Revised,
        "approved" => chapter.Status == ChapterStatus.Approved || chapter.Status == ChapterStatus.Published,
        "short" => targetWords > 0 && chapter.WordCount < targetWords * ShortRatio,
        "long" => targetWords > 0 && chapter.WordCount > targetWords * LongRatio,
        _ => true,
    };

    public string Label(string filter) => filter switch
    {
        "draft" => "草稿",
        "revised" => "已修订",
        "approved" => "已批准",
        "short" => "偏短",
        "long" => "偏长",
        _ => "全部",
    };

    /// <summary>解析 /filter 指令参数，返回规范筛选值；无法识别时返回空字符串。</summary>
    public string ParseCommandArg(string? arg)
    {
        string a = (arg ?? "").Trim().ToLowerInvariant();
        return a switch
        {
            "draft" or "草稿" => "draft",
            "revised" or "修订" or "已修订" => "revised",
            "approved" or "批准" or "已批准" => "approved",
            "short" or "短" or "偏短" or "太短" => "short",
            "long" or "长" or "偏长" or "太长" => "long",
            "all" or "全部" or "" => All,
            _ => "",
        };
    }

    public List<ChapterFileInfo> Apply(List<ChapterFileInfo> source, string filter, int targetWords = 0)
    {
        if (filter == All || string.IsNullOrEmpty(filter)) return source;
        var result = new List<ChapterFileInfo>(source.Count);
        foreach (var c in source)
            if (Matches(c, filter, targetWords)) result.Add(c);
        return result;
    }

    public int Count(List<ChapterFileInfo> source, string filter, int targetWords = 0)
    {
        int n = 0;
        foreach (var c in source)
            if (Matches(c, filter, targetWords)) n++;
        return n;
    }
}

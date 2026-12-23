using System.Collections.Generic;

namespace NovelAgent.Models;

public sealed class DailyWords
{
    public string Date { get; set; } = "";
    public int Words { get; set; }
}

/// <summary>每日码字统计与每日字数目标。</summary>
public sealed class WritingStats
{
    public int DailyGoal { get; set; } = 2000;
    public string Date { get; set; } = "";
    public int WordsToday { get; set; }
    public int TotalWords { get; set; }
    public List<DailyWords> History { get; set; } = new();
}

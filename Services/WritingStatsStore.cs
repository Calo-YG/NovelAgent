using System;
using System.Collections.Generic;
using System.Globalization;
using NovelAgent.Models;

namespace NovelAgent.Services;

/// <summary>持久化每日码字统计与每日字数目标（stats.json）。</summary>
public sealed class WritingStatsStore
{
    readonly string _path;
    WritingStats _stats = new();

    public WritingStatsStore(string? path = null)
    {
        _path = path ?? AppPaths.StatsFile;
        Load();
    }

    public WritingStats Stats => _stats;

    public void Load()
    {
        _stats = JsonUtil.ReadFile<WritingStats>(_path) ?? new WritingStats();
        _stats.History ??= new List<DailyWords>();
        if (_stats.DailyGoal <= 0) _stats.DailyGoal = 2000;
        if (RollDate()) Save();
    }

    public void Save() => JsonUtil.WriteFile(_path, _stats);

    public int AddWords(int delta)
    {
        if (delta <= 0) return _stats.WordsToday;
        RollDate();
        _stats.WordsToday += delta;
        _stats.TotalWords += delta;
        var today = _stats.History.Find(d => d.Date == _stats.Date);
        if (today is null)
        {
            today = new DailyWords { Date = _stats.Date };
            _stats.History.Add(today);
        }
        today.Words = _stats.WordsToday;
        if (_stats.History.Count > 60)
        {
            _stats.History.Sort((a, b) => string.CompareOrdinal(a.Date, b.Date));
            _stats.History.RemoveRange(0, _stats.History.Count - 60);
        }
        Save();
        return _stats.WordsToday;
    }

    public void SetGoal(int goal)
    {
        _stats.DailyGoal = Math.Clamp(goal, 100, 200000);
        Save();
    }

    public int GoalPercent()
    {
        if (_stats.DailyGoal <= 0) return 0;
        return (int)Math.Round(Math.Min(1.0, _stats.WordsToday / (double)_stats.DailyGoal) * 100);
    }

    /// <summary>当前连续码字天数；今天尚未码字时，从昨天开始向前计算。</summary>
    public int CurrentStreak()
    {
        var map = BuildDayMap();
        var cursor = DateTime.Today;
        string today = cursor.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (!map.TryGetValue(today, out int todayWords) || todayWords <= 0)
            cursor = cursor.AddDays(-1);
        int streak = 0;
        while (map.TryGetValue(cursor.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), out int words) && words > 0)
        {
            streak++;
            cursor = cursor.AddDays(-1);
        }
        return streak;
    }

    /// <summary>历史最长连续码字天数。</summary>
    public int LongestStreak()
    {
        var dates = new List<DateTime>();
        foreach (var d in BuildDayMap())
        {
            if (d.Value <= 0) continue;
            if (DateTime.TryParseExact(d.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                dates.Add(date);
        }
        if (dates.Count == 0) return 0;
        dates.Sort();
        int longest = 1;
        int run = 1;
        for (int i = 1; i < dates.Count; i++)
        {
            if ((dates[i] - dates[i - 1]).TotalDays == 1) run++;
            else run = 1;
            if (run > longest) longest = run;
        }
        return longest;
    }

    /// <summary>返回最近 count 天（从早到晚）的码字记录，没有码字的日期补 0。</summary>
    public List<DailyWords> LastDays(int count = 7)
    {
        if (count <= 0) return new List<DailyWords>();
        var map = BuildDayMap();
        var result = new List<DailyWords>(count);
        var start = DateTime.Today.AddDays(-(count - 1));
        for (int i = 0; i < count; i++)
        {
            string date = start.AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            map.TryGetValue(date, out int words);
            result.Add(new DailyWords { Date = date, Words = words });
        }
        return result;
    }

    Dictionary<string, int> BuildDayMap()
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var d in _stats.History)
        {
            if (string.IsNullOrWhiteSpace(d.Date)) continue;
            map[d.Date] = Math.Max(map.TryGetValue(d.Date, out int existing) ? existing : 0, d.Words);
        }
        string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (_stats.Date == today && _stats.WordsToday > 0)
            map[today] = Math.Max(map.TryGetValue(today, out int existingToday) ? existingToday : 0, _stats.WordsToday);
        return map;
    }

    /// <summary>跨天时重置今日字数；返回是否发生了重置。</summary>
    public bool RollDate()
    {
        string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (_stats.Date == today) return false;
        _stats.Date = today;
        _stats.WordsToday = 0;
        return true;
    }
}

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NovelAgent.Models;

namespace NovelAgent.Services;

public sealed class BookRuleSet
{
    public List<string> Forbidden { get; } = new();
    public List<string> FatiguedWords { get; } = new();
    public List<string> ExtraAuditDimensions { get; } = new();
    public List<string> WriterInstructions { get; } = new();
}

public static class DeterministicValidator
{
    static readonly string[] TransitionWords = { "仿佛", "忽然", "竟然", "突然", "似乎" };

    static readonly string[] MetaNarrativeWords =
    {
        "镜头", "画面", "观众", "读者", "屏幕", "剧本", "旁白", "这一幕", "特写", "仿佛在诉说",
    };

    static readonly string[] ReportWords =
    {
        "综上所述", "总而言之", "值得注意的是", "数据显示", "从某种意义上说", "换句话说", "与此同时",
    };

    static readonly string[] MoralizingWords =
    {
        "显然", "不言而喻", "毋庸置疑", "毫无疑问", "显而易见", "由此可见",
    };

    static readonly string[] CollectiveReactionPhrases =
    {
        "全场震惊", "众人皆惊", "所有人都愣住", "鸦雀无声", "一片哗然", "倒吸一口凉气", "全场哗然", "众人震惊", "所有人都惊呆了",
    };

    static readonly string[] AiMarkerWords =
    {
        "仿佛", "似乎", "不禁", "缓缓", "微微", "淡淡", "轻轻", "嘴角勾起", "眼中闪过", "深吸一口气",
        "心中暗道", "不由得", "下意识", "若有所思", "意味深长", "不易察觉", "一丝", "一抹", "一股",
        "仿佛整个世界都安静了", "空气仿佛凝固", "时间仿佛静止", "眼神复杂", "嘴角微微上扬", "心中一凛",
        "瞳孔骤缩", "倒吸一口凉气", "不由自主", "难以言喻", "莫名的", "仿佛在诉说",
    };

    static readonly Regex ForbiddenPatternRegex = new(
        @"(不是[^。！？\n]{0,30}而是)|(并非[^。！？\n]{0,30}而是)|(不是[^。！？\n]{0,20}，是)",
        RegexOptions.Compiled);

    static readonly Regex SentenceSplitRegex = new(@"[。！？!?…]+", RegexOptions.Compiled);

    public static ValidationResult Validate(string content, Book book, GenreConfig genre, string bookRules)
    {
        var result = new ValidationResult();
        string text = content ?? "";
        result.WordCount = Chapter.CountWords(text);
        result.AiMarkerCount = CountAiMarkers(text);

        var paragraphs = SplitParagraphs(text);
        result.ParagraphCount = paragraphs.Count;

        var rules = ParseBookRules(bookRules);

        // 1. 禁用句式
        var forbiddenMatches = ForbiddenPatternRegex.Matches(text);
        if (forbiddenMatches.Count > 0)
        {
            result.Issues.Add(new ValidationIssue
            {
                Rule = "禁用句式",
                Severity = AuditSeverity.Major,
                Message = $"出现 {forbiddenMatches.Count} 处「不是……而是……」类句式",
                Excerpt = Excerpt(text, forbiddenMatches[0].Index, forbiddenMatches[0].Length),
                Count = forbiddenMatches.Count,
            });
        }

        // 2. 破折号
        int dashCount = CountOccurrences(text, "——");
        if (dashCount > 0)
        {
            int idx = text.IndexOf("——", StringComparison.Ordinal);
            result.Issues.Add(new ValidationIssue
            {
                Rule = "破折号禁用",
                Severity = AuditSeverity.Major,
                Message = $"出现 {dashCount} 处破折号「——」",
                Excerpt = Excerpt(text, idx, 2),
                Count = dashCount,
            });
        }

        // 3. 转折词密度
        int transitionCount = 0;
        foreach (var word in TransitionWords) transitionCount += CountOccurrences(text, word);
        int allowedTransition = Math.Max(1, result.WordCount / 3000);
        if (transitionCount > allowedTransition)
        {
            result.Issues.Add(new ValidationIssue
            {
                Rule = "转折词密度",
                Severity = AuditSeverity.Minor,
                Message = $"仿佛/忽然/竟然/突然/似乎 共出现 {transitionCount} 次，超过上限 {allowedTransition} 次",
                Count = transitionCount,
            });
        }

        // 4. 高疲劳词
        var fatigued = new HashSet<string>(StringComparer.Ordinal);
        foreach (var w in genre.FatiguedWords) fatigued.Add(w);
        foreach (var w in rules.FatiguedWords) fatigued.Add(w);
        foreach (var word in fatigued)
        {
            if (string.IsNullOrWhiteSpace(word)) continue;
            int count = CountOccurrences(text, word);
            if (count > 1)
            {
                int idx = text.IndexOf(word, StringComparison.Ordinal);
                result.Issues.Add(new ValidationIssue
                {
                    Rule = "高疲劳词",
                    Severity = AuditSeverity.Minor,
                    Message = $"高疲劳词「{word}」出现 {count} 次（上限 1 次）",
                    Excerpt = Excerpt(text, idx, word.Length),
                    Count = count,
                });
            }
        }

        // 5. 元叙事
        AddPhraseIssues(result, text, MetaNarrativeWords, "元叙事", AuditSeverity.Major, "出现元叙事/镜头化表述");

        // 6. 报告术语
        AddPhraseIssues(result, text, ReportWords, "报告术语", AuditSeverity.Major, "出现报告/分析式术语");

        // 7. 作者说教
        AddPhraseIssues(result, text, MoralizingWords, "作者说教", AuditSeverity.Minor, "出现作者说教式表述");

        // 8. 集体反应套话
        AddPhraseIssues(result, text, CollectiveReactionPhrases, "集体反应套话", AuditSeverity.Major, "出现集体反应套话");

        // 9. 连续「了」结尾
        int maxConsecutiveLe = MaxConsecutiveLeSentences(text);
        if (maxConsecutiveLe >= 4)
        {
            result.Issues.Add(new ValidationIssue
            {
                Rule = "连续「了」结尾",
                Severity = AuditSeverity.Minor,
                Message = $"出现连续 {maxConsecutiveLe} 句以「了」结尾",
                Count = maxConsecutiveLe,
            });
        }

        // 10. 段落长度
        int longParagraphs = 0;
        foreach (var p in paragraphs)
            if (p.Length > 300) longParagraphs++;
        if (longParagraphs >= 2)
        {
            result.Issues.Add(new ValidationIssue
            {
                Rule = "段落长度",
                Severity = AuditSeverity.Minor,
                Message = $"有 {longParagraphs} 个段落超过 300 字",
                Count = longParagraphs,
            });
        }

        // 11. 本书禁忌
        foreach (var ban in rules.Forbidden)
        {
            if (string.IsNullOrWhiteSpace(ban)) continue;
            int count = CountOccurrences(text, ban);
            if (count > 0)
            {
                int idx = text.IndexOf(ban, StringComparison.Ordinal);
                result.Issues.Add(new ValidationIssue
                {
                    Rule = "本书禁忌",
                    Severity = AuditSeverity.Major,
                    Message = $"命中本书禁忌「{ban}」{count} 次",
                    Excerpt = Excerpt(text, idx, ban.Length),
                    Count = count,
                });
            }
        }

        // 12. AI 痕迹提示
        int allowedMarkers = Math.Max(6, result.WordCount / 500);
        if (result.AiMarkerCount > allowedMarkers)
        {
            result.Issues.Add(new ValidationIssue
            {
                Rule = "AI 痕迹",
                Severity = AuditSeverity.Info,
                Message = $"AI 痕迹词共 {result.AiMarkerCount} 处（建议 ≤ {allowedMarkers}）",
                Count = result.AiMarkerCount,
            });
        }

        return result;
    }

    public static int CountAiMarkers(string text)
    {
        int count = 0;
        foreach (var word in AiMarkerWords) count += CountOccurrences(text, word);
        return count;
    }

    public static BookRuleSet ParseBookRules(string? markdown)
    {
        var rules = new BookRuleSet();
        if (string.IsNullOrWhiteSpace(markdown)) return rules;

        string current = "";
        foreach (var rawLine in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                current = line.Substring(3).Trim();
                continue;
            }
            if (!line.StartsWith("- ", StringComparison.Ordinal) && !line.StartsWith("* ", StringComparison.Ordinal))
                continue;
            string item = line.Substring(2).Trim();
            if (item.Length == 0) continue;

            if (current.Contains("禁忌", StringComparison.Ordinal)) rules.Forbidden.Add(item);
            else if (current.Contains("疲劳", StringComparison.Ordinal)) rules.FatiguedWords.Add(item);
            else if (current.Contains("审校维度", StringComparison.Ordinal)) rules.ExtraAuditDimensions.Add(item);
            else if (current.Contains("写手", StringComparison.Ordinal) || current.Contains("指令", StringComparison.Ordinal))
                rules.WriterInstructions.Add(item);
        }
        return rules;
    }

    static void AddPhraseIssues(ValidationResult result, string text, string[] phrases, string rule, AuditSeverity severity, string message)
    {
        int total = 0;
        string? firstExcerpt = null;
        foreach (var phrase in phrases)
        {
            int count = CountOccurrences(text, phrase);
            if (count <= 0) continue;
            total += count;
            if (firstExcerpt is null)
            {
                int idx = text.IndexOf(phrase, StringComparison.Ordinal);
                firstExcerpt = Excerpt(text, idx, phrase.Length);
            }
        }
        if (total > 0)
        {
            result.Issues.Add(new ValidationIssue
            {
                Rule = rule,
                Severity = severity,
                Message = $"{message}（共 {total} 处）",
                Excerpt = firstExcerpt,
                Count = total,
            });
        }
    }

    static int MaxConsecutiveLeSentences(string text)
    {
        int max = 0;
        int current = 0;
        foreach (var raw in SentenceSplitRegex.Split(text))
        {
            string s = raw.Trim();
            if (s.Length == 0) continue;
            if (s.EndsWith("了", StringComparison.Ordinal))
            {
                current++;
                if (current > max) max = current;
            }
            else
            {
                current = 0;
            }
        }
        return max;
    }

    static List<string> SplitParagraphs(string text)
    {
        var list = new List<string>();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            string p = raw.Trim();
            if (p.Length > 0) list.Add(p);
        }
        return list;
    }

    static int CountOccurrences(string text, string needle)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }

    static string Excerpt(string text, int index, int length)
    {
        if (index < 0) return "";
        int start = Math.Max(0, index - 12);
        int end = Math.Min(text.Length, index + length + 12);
        string s = text.Substring(start, end - start).Replace("\n", " ").Replace("\r", " ");
        return s.Trim();
    }
}

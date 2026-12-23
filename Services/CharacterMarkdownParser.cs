using System;
using System.Collections.Generic;
using System.Text;
using NovelAgent.Models;

namespace NovelAgent.Services;

/// <summary>把人物设定 Markdown 解析为结构化 CharacterProfile，供长篇记忆与自生长使用。</summary>
public static class CharacterMarkdownParser
{
    public static List<CharacterProfile> Parse(string markdown)
    {
        var list = new List<CharacterProfile>();
        if (string.IsNullOrWhiteSpace(markdown)) return list;
        CharacterProfile? current = null;
        var desc = new StringBuilder();
        foreach (string raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("## ", StringComparison.Ordinal) || line.StartsWith("### ", StringComparison.Ordinal))
            {
                Flush(list, current, desc);
                string heading = line.TrimStart('#').Trim();
                string name = heading;
                string roleHint = "";
                int open = heading.LastIndexOf('（');
                int close = heading.LastIndexOf('）');
                if (open > 0 && close > open)
                {
                    roleHint = heading.Substring(open + 1, close - open - 1);
                    name = heading.Substring(0, open).Trim();
                }
                else
                {
                    int pOpen = heading.LastIndexOf('(');
                    int pClose = heading.LastIndexOf(')');
                    if (pOpen > 0 && pClose > pOpen)
                    {
                        roleHint = heading.Substring(pOpen + 1, pClose - pOpen - 1);
                        name = heading.Substring(0, pOpen).Trim();
                    }
                }
                name = name.Trim('*', ' ', '：', ':');
                if (name.Length == 0) continue;
                current = new CharacterProfile
                {
                    Id = JsonUtil.NewId("char"),
                    Name = name,
                    Role = ParseRole(roleHint),
                    CreatedAt = JsonUtil.Now(),
                    UpdatedAt = JsonUtil.Now(),
                };
                desc.Clear();
                continue;
            }
            if (current is null) continue;
            if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            {
                string item = line.Substring(2).Trim();
                int sep = item.IndexOfAny(new[] { '：', ':' });
                string key = sep > 0 ? item.Substring(0, sep).Trim() : "";
                string value = sep > 0 ? item.Substring(sep + 1).Trim() : item;
                if (value.Length == 0) continue;
                ApplyField(current, key, value, desc);
                continue;
            }
            if (line.StartsWith("#", StringComparison.Ordinal)) continue;
            desc.AppendLine(line);
        }
        Flush(list, current, desc);
        return list;
    }

    static void Flush(List<CharacterProfile> list, CharacterProfile? profile, StringBuilder desc)
    {
        if (profile is null) return;
        if (profile.Description.Length == 0 && desc.Length > 0)
            profile.Description = desc.ToString().Trim();
        desc.Clear();
        if (profile.Name.Length > 0) list.Add(profile);
    }

    static void ApplyField(CharacterProfile p, string key, string value, StringBuilder desc)
    {
        string k = key.Replace(" ", "");
        if (k.Contains("性格") || k.Contains("特质"))
        {
            p.Personality = p.Personality.Length == 0 ? value : p.Personality + "；" + value;
            foreach (string t in Split(value))
                if (!p.Traits.Contains(t)) p.Traits.Add(t);
            if (p.Traits.Count > 8) p.Traits.RemoveRange(8, p.Traits.Count - 8);
            return;
        }
        if (k.Contains("动机") || k.Contains("目标") || k.Contains("欲望"))
        {
            p.Motivation = value;
            return;
        }
        if (k.Contains("背景") || k.Contains("经历") || k.Contains("身世"))
        {
            p.Background = value;
            return;
        }
        if (k.Contains("说话") || k.Contains("台词") || k.Contains("语言") || k.Contains("口癖"))
        {
            p.SpeechStyle = value;
            FillVoice(p.Voice, value);
            return;
        }
        if (k.Contains("行为"))
        {
            foreach (string item in SplitPatterns(value))
                if (!p.BehaviorPatterns.Contains(item)) p.BehaviorPatterns.Add(item);
            if (p.BehaviorPatterns.Count > 8) p.BehaviorPatterns.RemoveRange(8, p.BehaviorPatterns.Count - 8);
            return;
        }
        if (k.Contains("关系"))
        {
            p.Relationships = value;
            return;
        }
        if (k.Contains("成长") || k.Contains("弧线"))
        {
            p.GrowthDirection = value;
            return;
        }
        if (k.Contains("身份") || k.Contains("外貌") || k.Contains("描述") || k.Contains("定位"))
        {
            if (p.Description.Length == 0) p.Description = value;
            else desc.AppendLine(value);
            if (k.Contains("身份")) p.Tags.Add(value);
            return;
        }
        desc.AppendLine(key.Length > 0 ? key + "：" + value : value);
    }

    static void FillVoice(CharacterVoice v, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        foreach (string seg in text.Split(new[] { '；', ';', '。', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string s = seg.Trim();
            if (s.Length == 0) continue;
            if (s.StartsWith("语气", StringComparison.Ordinal)) { if (v.Tone.Length == 0) v.Tone = StripPrefix(s, "语气"); continue; }
            if (s.StartsWith("节奏", StringComparison.Ordinal) || s.StartsWith("语速", StringComparison.Ordinal)) { if (v.Pace.Length == 0) v.Pace = StripPrefix(StripPrefix(s, "节奏"), "语速"); continue; }
            if (s.StartsWith("用词", StringComparison.Ordinal)) { if (v.Vocabulary.Length == 0) v.Vocabulary = StripPrefix(s, "用词"); continue; }
            if (s.StartsWith("句式", StringComparison.Ordinal)) { if (v.SentenceStyle.Length == 0) v.SentenceStyle = StripPrefix(s, "句式"); continue; }
            if (s.StartsWith("沉默", StringComparison.Ordinal)) { if (v.SilenceStyle.Length == 0) v.SilenceStyle = StripPrefix(StripPrefix(s, "沉默时"), "沉默"); continue; }
            if (s.StartsWith("口头禅", StringComparison.Ordinal))
            {
                foreach (string c in SplitPatterns(StripPrefix(s, "口头禅")))
                    if (!v.Catchphrases.Contains(c)) v.Catchphrases.Add(c);
                continue;
            }
            if (s.StartsWith("口癖", StringComparison.Ordinal))
            {
                foreach (string c in SplitPatterns(StripPrefix(s, "口癖")))
                    if (!v.VerbalTics.Contains(c)) v.VerbalTics.Add(c);
                continue;
            }
            if (s.StartsWith("示例", StringComparison.Ordinal) || s.Contains("「") || s.Contains("\"") || s.Contains("“"))
            {
                v.DialogueSamples.Add(s);
                continue;
            }
            if (v.Tone.Length == 0) v.Tone = s;
        }
    }

    static string StripPrefix(string text, string prefix)
    {
        if (!text.StartsWith(prefix, StringComparison.Ordinal)) return text;
        return text.Substring(prefix.Length).TrimStart('：', ':', ' ', '，', ',');
    }

    static CharacterRole ParseRole(string hint)
    {
        string h = hint ?? "";
        if (h.Contains("反派") || h.Contains("对手") || h.Contains("敌")) return CharacterRole.Antagonist;
        if (h.Contains("主角") || h.Contains("男主") || h.Contains("女主")) return CharacterRole.Protagonist;
        if (h.Contains("龙套") || h.Contains("路人")) return CharacterRole.Minor;
        return CharacterRole.Supporting;
    }

    static List<string> Split(string text)
    {
        var parts = text.Split(new[] { '、', '，', ',', '；', ';', '/', '|' }, StringSplitOptions.RemoveEmptyEntries);
        var list = new List<string>();
        foreach (string p in parts)
        {
            string t = p.Trim().TrimEnd('。', '！', '!', '）', ')');
            if (t.Length == 0 || t.Length > 16) continue;
            if (!list.Contains(t)) list.Add(t);
        }
        return list;
    }

    static List<string> SplitPatterns(string text)
    {
        var parts = text.Split(new[] { '；', ';', '、', '|' }, StringSplitOptions.RemoveEmptyEntries);
        var list = new List<string>();
        foreach (string p in parts)
        {
            string t = p.Trim().TrimEnd('。', '！', '!');
            if (t.Length == 0) continue;
            if (!list.Contains(t)) list.Add(t);
        }
        return list;
    }
}

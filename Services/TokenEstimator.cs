using System;
using System.Text;

namespace NovelAgent.Services;

/// <summary>粗略的 token 估算：中文按 1 字 1 token，英文/数字按 4 字符 1 token。</summary>
public static class TokenEstimator
{
    public static long Estimate(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        long cjk = 0;
        long other = 0;
        foreach (char c in text)
        {
            if (c >= 0x2E80) cjk++;
            else other++;
        }
        return cjk + (other + 3) / 4;
    }

    /// <summary>按 token 预算截断文本（保守按 1 字符 ≈ 1 token 估算）。</summary>
    public static string TruncateToTokens(string? text, long maxTokens)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (maxTokens <= 0) return "";
        if (Estimate(text) <= maxTokens) return text;
        int len = (int)Math.Min(text.Length, maxTokens);
        if (len <= 0) return "";
        return text.Substring(0, len) + "\n…（已截断）";
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NovelAgent.Models;

namespace NovelAgent.Services;

/// <summary>
/// 网络书籍探索：检索 Project Gutenberg 公开版权书库，并抓取其纯文本正文节选，
/// 供文风训练与拆书作为参考样本。仅访问公开版权书库，不抓取受版权保护的网站。
/// </summary>
public class WebBookExploreService
{
    const string BaseUrl = "https://www.gutenberg.org";
    static readonly HttpClient SharedHttp = CreateHttpClient();

    readonly HttpClient _http;

    public WebBookExploreService() : this(SharedHttp)
    {
    }

    public WebBookExploreService(HttpClient http)
    {
        _http = http ?? SharedHttp;
    }

    static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; NovelAgent/1.0; book-explorer)");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html,text/plain;q=0.9,*/*;q=0.8");
        return client;
    }

    /// <summary>搜索公开版权书籍；关键词为空时返回下载榜热门书籍。</summary>
    public virtual async Task<List<WebBookCandidate>> SearchAsync(string? query, int limit = 12, CancellationToken ct = default)
    {
        string q = (query ?? "").Trim();
        string url = q.Length == 0
            ? BaseUrl + "/ebooks/search/?sort_order=downloads"
            : BaseUrl + "/ebooks/search/?query=" + Uri.EscapeDataString(q);
        using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"书库返回 HTTP {(int)resp.StatusCode}。");
        string html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseSearchHtml(html, Math.Max(1, Math.Min(limit, 30)));
    }

    /// <summary>获取指定书籍的正文节选（截取到 maxChars 以内并保留段落边界）。</summary>
    public virtual async Task<WebBookExcerpt> FetchExcerptAsync(string id, int maxChars = 5000, CancellationToken ct = default)
    {
        string bookId = (id ?? "").Trim();
        if (bookId.Length == 0 || !bookId.All(char.IsDigit))
            return new WebBookExcerpt { Success = false, Error = "无效的书籍编号。" };
        string url = $"{BaseUrl}/cache/epub/{bookId}/pg{bookId}.txt";
        try
        {
            using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return new WebBookExcerpt { Success = false, Id = bookId, Error = $"无法获取正文（HTTP {(int)resp.StatusCode}）。" };
            byte[] bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            string raw = Encoding.UTF8.GetString(bytes);
            return ExtractExcerpt(bookId, raw, maxChars);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new WebBookExcerpt { Success = false, Id = bookId, Error = "获取正文超时，请检查网络后重试。" };
        }
    }

    /// <summary>解析 Gutenberg 搜索结果页 HTML（供单元测试与离线解析）。</summary>
    public static List<WebBookCandidate> ParseSearchHtml(string? html, int limit = 12)
    {
        var list = new List<WebBookCandidate>();
        if (string.IsNullOrWhiteSpace(html)) return list;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var blocks = Regex.Matches(html, "<li[^>]*class=\"booklink\"[^>]*>(.*?)</li>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        foreach (Match block in blocks)
        {
            string body = block.Groups[1].Value;
            var idMatch = Regex.Match(body, "href=\"/ebooks/(\\d+)\"", RegexOptions.IgnoreCase);
            if (!idMatch.Success) continue;
            string id = idMatch.Groups[1].Value;
            if (!seen.Add(id)) continue;
            string title = ExtractSpan(body, "title");
            if (title.Length == 0) continue;
            list.Add(new WebBookCandidate
            {
                Id = id,
                Title = title,
                Author = ExtractSpan(body, "subtitle"),
                Extra = ExtractSpan(body, "extra"),
                Source = "Project Gutenberg",
            });
            if (list.Count >= limit) break;
        }
        return list;
    }

    static string ExtractSpan(string html, string className)
    {
        var m = Regex.Match(html, $"<span[^>]*class=\"[^\"]*\\b{Regex.Escape(className)}\\b[^\"]*\"[^>]*>(.*?)</span>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!m.Success) return "";
        string text = Regex.Replace(m.Groups[1].Value, "<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text);
        return Regex.Replace(text, "\\s+", " ").Trim();
    }

    /// <summary>从 Gutenberg 纯文本中剥离版权头尾、提取元数据与正文节选。</summary>
    public static WebBookExcerpt ExtractExcerpt(string id, string? raw, int maxChars = 5000)
    {
        var excerpt = new WebBookExcerpt { Id = id ?? "", Success = false };
        if (string.IsNullOrWhiteSpace(raw))
        {
            excerpt.Error = "正文为空。";
            return excerpt;
        }
        string text = raw.Replace("\r\n", "\n").Replace('\r', '\n').TrimStart('\uFEFF');
        string headForMeta = text.Length > 8000 ? text.Substring(0, 8000) : text;
        excerpt.Title = ExtractMeta(headForMeta, "Title");
        excerpt.Author = ExtractMeta(headForMeta, "Author");
        excerpt.Language = ExtractMeta(headForMeta, "Language");

        var start = Regex.Match(text, "\\*\\*\\*\\s*START OF (?:THE|THIS) PROJECT GUTENBERG EBOOK[^*\\n]*\\*\\*\\*", RegexOptions.IgnoreCase);
        var end = Regex.Match(text, "\\*\\*\\*\\s*END OF (?:THE|THIS) PROJECT GUTENBERG EBOOK[^*\\n]*\\*\\*\\*", RegexOptions.IgnoreCase);
        if (start.Success)
        {
            int from = start.Index + start.Length;
            int to = end.Success && end.Index > from ? end.Index : text.Length;
            text = text.Substring(from, to - from);
        }
        text = Regex.Replace(text, "\n{3,}", "\n\n").Trim();
        if (text.Length == 0)
        {
            excerpt.Error = "正文内容为空。";
            return excerpt;
        }
        int proseStart = FindProseStart(text);
        if (proseStart > 0) text = text.Substring(proseStart).Trim();
        excerpt.TotalChars = text.Length;
        excerpt.Text = BuildExcerpt(text, maxChars);
        excerpt.Success = true;
        return excerpt;
    }

    static readonly Regex ChapterHeadRegex = new(
        @"(?im)^[ \t]*(?:(?:chapter|stave|book|part)\s+(?:[ivxlcdm]+|\d+|one|two|three|four|five|six|seven|eight|nine|ten)\b[^\n]*|第[一二三四五六七八九十百零〇0-9]{1,8}[回章节卷篇][^\n]*)$",
        RegexOptions.Multiline | RegexOptions.IgnoreCase);

    /// <summary>跳过序言、目录与插图说明，尽量从正文第一章开始取样。</summary>
    static int FindProseStart(string text)
    {
        int limit = Math.Min(text.Length, 300_000);
        foreach (Match m in ChapterHeadRegex.Matches(text))
        {
            if (m.Index > limit) break;
            int windowLen = Math.Min(1600, text.Length - m.Index);
            if (windowLen <= m.Length + 20) continue;
            string window = text.Substring(m.Index, windowLen);
            var next = ChapterHeadRegex.Match(window, Math.Min(window.Length, m.Length + 5));
            int segEnd = next.Success ? next.Index : window.Length;
            if (segEnd < 260) continue;
            string segment = segEnd > 1200 ? window.Substring(0, 1200) : window.Substring(0, segEnd);
            if (!LooksLikeProse(segment)) continue;
            return m.Index;
        }
        return 0;
    }

    static bool LooksLikeProse(string window)
    {
        int cjk = 0, letters = 0, lower = 0;
        foreach (char c in window)
        {
            if (c >= 0x4E00 && c <= 0x9FFF) cjk++;
            else if (char.IsLetter(c))
            {
                letters++;
                if (char.IsLower(c)) lower++;
            }
        }
        return cjk >= 120 || (letters >= 220 && lower >= letters * 0.55);
    }

    static string BuildExcerpt(string text, int maxChars)
    {
        if (maxChars < 100) maxChars = 100;
        if (text.Length <= maxChars) return text;
        int cut = maxChars;
        int nl = text.LastIndexOf('\n', cut - 1);
        if (nl >= (int)(maxChars * 0.65)) cut = nl;
        string part = text.Substring(0, cut).TrimEnd();
        return part + $"\n\n…（节选，原文共 {text.Length:N0} 字）";
    }

    static string ExtractMeta(string header, string name)
    {
        var m = Regex.Match(header, $"^{Regex.Escape(name)}:\\s*(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        if (!m.Success) return "";
        string value = WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
        if (value.Length > 160) value = value.Substring(0, 160);
        return value;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using NovelAgent.Models;
using NovelAgent.Services;

namespace NovelAgent.Components;

/// <summary>探索网络书籍：在文风训练与拆书中检索公开版权书库并载入正文节选。</summary>
public sealed partial class StudioState
{
    public WebBookExploreState StyleExplore { get; private set; } = null!;
    public WebBookExploreState DeconstructExplore { get; private set; } = null!;

    void InitExploreStates()
    {
        StyleExplore = new WebBookExploreState();
        DeconstructExplore = new WebBookExploreState();
    }

    public void SearchWebBooks(bool forStyle) => _ = SearchWebBooksAsync(forStyle ? StyleExplore : DeconstructExplore);

    public void LoadWebBook(bool forStyle, string id) => _ = LoadWebBookAsync(forStyle ? StyleExplore : DeconstructExplore, id, forStyle);

    public void SearchStyleWebBooks() => SearchWebBooks(true);
    public void SearchDeconstructWebBooks() => SearchWebBooks(false);
    public void LoadStyleWebBook(string id) => LoadWebBook(true, id);
    public void LoadDeconstructWebBook(string id) => LoadWebBook(false, id);

    async Task SearchWebBooksAsync(WebBookExploreState exp)
    {
        if (exp.Searching.Value || exp.Loading.Value) return;
        exp.Searching.Value = true;
        exp.Results.Value = new List<WebBookCandidate>();
        exp.Status.Value = "正在探索 Project Gutenberg 公开版权书库…";
        try
        {
            string q = (exp.Query.Value ?? "").Trim();
            var list = await BookExplorer.SearchAsync(q, 12);
            exp.Results.Value = list;
            if (list.Count == 0)
                exp.Status.Value = "没有找到相关书籍，换个关键词试试（支持中英文，例如 Dickens、西游记、Chinese novel）。";
            else if (q.Length == 0)
                exp.Status.Value = $"热门公开版权书籍共 {list.Count} 本，选择一本载入正文节选。";
            else
                exp.Status.Value = $"找到 {list.Count} 本公开版权书籍，选择一本载入正文节选。";
        }
        catch (Exception ex)
        {
            exp.Status.Value = "搜索失败：" + FriendlyExploreError(ex);
            AddLog("warn", "网络书籍探索失败：" + ex.Message);
        }
        finally
        {
            exp.Searching.Value = false;
        }
    }

    async Task LoadWebBookAsync(WebBookExploreState exp, string id, bool forStyle)
    {
        if (exp.Loading.Value || exp.Searching.Value) return;
        if (!EnsureBook()) return;
        string bookId = (id ?? "").Trim();
        if (bookId.Length == 0) return;
        var candidate = exp.Results.Value.FirstOrDefault(b => b.Id == bookId);
        exp.Loading.Value = true;
        exp.ActiveId.Value = bookId;
        exp.Status.Value = $"正在获取《{candidate?.Title ?? bookId}》正文节选…";
        try
        {
            int maxChars = forStyle ? 5000 : 10000;
            var excerpt = await BookExplorer.FetchExcerptAsync(bookId, maxChars);
            if (!excerpt.Success)
            {
                exp.Status.Value = "获取正文失败：" + excerpt.Error;
                AddLog("warn", "网络书籍载入失败：" + excerpt.Error);
                return;
            }
            string title = !string.IsNullOrWhiteSpace(excerpt.Title) ? excerpt.Title
                : !string.IsNullOrWhiteSpace(candidate?.Title) ? candidate!.Title : "Project Gutenberg #" + bookId;
            string author = !string.IsNullOrWhiteSpace(excerpt.Author) ? excerpt.Author : candidate?.Author ?? "";
            string source = FormatExploreSource(title, author, excerpt);
            if (forStyle)
            {
                StyleSampleChaptersInput.Value = "";
                StyleReferenceTextInput.Value = excerpt.Text;
                exp.Status.Value = "已载入「参考文本」并清空章节取样，点击「开始训练」即可按该书文风训练。";
            }
            else
            {
                DeconstructChaptersInput.Value = "";
                DeconstructReferenceTitleInput.Value = string.IsNullOrWhiteSpace(author) ? title : $"{title} / {author}";
                DeconstructReferenceTextInput.Value = excerpt.Text;
                exp.Status.Value = "已填入参考书名与「参考文本」并清空章节取样，点击「开始拆书」即可拆解该书。";
            }
            exp.LoadedSource.Value = source;
            AddLog("success", $"已从 Project Gutenberg 载入《{title}》节选 {excerpt.Text.Length:N0} 字（原文 {excerpt.TotalChars:N0} 字）。");
            try { Toasts.Success("已载入网络书籍", $"《{title}》节选 {excerpt.Text.Length:N0} 字"); } catch { }
        }
        catch (Exception ex)
        {
            exp.Status.Value = "获取正文失败：" + FriendlyExploreError(ex);
            AddLog("warn", "网络书籍载入失败：" + ex.Message);
        }
        finally
        {
            exp.Loading.Value = false;
            exp.ActiveId.Value = "";
        }
    }

    static string FormatExploreSource(string title, string author, WebBookExcerpt excerpt)
    {
        string who = string.IsNullOrWhiteSpace(author) ? "" : " / " + author;
        string lang = string.IsNullOrWhiteSpace(excerpt.Language) ? "" : " · " + excerpt.Language;
        return $"《{title}》{who}{lang} · 节选 {excerpt.Text.Length:N0} 字 / 原文 {excerpt.TotalChars:N0} 字";
    }

    static string FriendlyExploreError(Exception ex)
    {
        if (ex is TaskCanceledException || ex is TimeoutException) return "请求超时，请检查网络后重试。";
        if (ex is HttpRequestException) return "无法访问 Project Gutenberg，请检查网络连接。";
        return string.IsNullOrWhiteSpace(ex.Message) ? "网络请求失败。" : ex.Message;
    }
}

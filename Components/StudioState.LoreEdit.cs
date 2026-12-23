using System;
using System.Globalization;
using System.Linq;
using AwAUI.UI;
using NovelAgent.Services;

namespace NovelAgent.Components;

/// <summary>资料库文档编辑：直接编辑并保存大纲、世界观、人物、规则、文风指南与拆书报告。</summary>
public sealed partial class StudioState
{
    public State<bool> LoreEditing { get; private set; } = null!;
    public State<string> LoreEditContent { get; private set; } = null!;
    public State<string> LoreEditNotice { get; private set; } = null!;

    void InitLoreEditStates()
    {
        LoreEditing = new State<bool>(false);
        LoreEditContent = new State<string>("");
        LoreEditNotice = new State<string>("");
    }

    public bool CanEditLore() => HasBook();

    public string LoreEditNoticeText() => LoreEditNotice?.Value ?? "";

    public void ClearLoreEditNotice()
    {
        if (LoreEditNotice is not null) LoreEditNotice.Value = "";
    }

    public void BeginLoreEdit()
    {
        if (!EnsureBook()) return;
        string id = SelectedBookId.Value;
        LoreEditContent.Value = Store.ReadDoc(id, LoreDocFile());
        LoreEditing.Value = true;
        LoreEditNotice.Value = "";
    }

    public void CancelLoreEdit()
    {
        if (LoreEditing is null) return;
        LoreEditing.Value = false;
        if (LoreEditContent is not null) LoreEditContent.Value = "";
        if (LoreEditNotice is not null) LoreEditNotice.Value = "";
    }

    public void SaveLoreEdit()
    {
        if (LoreEditing is null || !LoreEditing.Value) return;
        if (!EnsureBook()) return;
        if (WriteLoreEdit(LoreDocFile(), LoreEditContent.Value ?? "", showToast: true, auto: false))
            LoreEditing.Value = false;
    }

    /// <summary>离开当前文档或页面时自动保存未提交的编辑；保存失败时返回 false 以阻止离开。</summary>
    public bool CommitLoreEditIfDirty()
    {
        if (LoreEditing is null || !LoreEditing.Value) return true;
        if (!HasBook())
        {
            CancelLoreEdit();
            return true;
        }
        string id = SelectedBookId.Value;
        string file = LoreDocFile();
        string edited = LoreEditContent.Value ?? "";
        string saved = Store.ReadDoc(id, file);
        if (string.Equals(edited, saved, StringComparison.Ordinal))
        {
            LoreEditing.Value = false;
            LoreEditNotice.Value = "";
            return true;
        }
        if (!WriteLoreEdit(file, edited, showToast: false, auto: true)) return false;
        LoreEditing.Value = false;
        return true;
    }

    bool WriteLoreEdit(string file, string content, bool showToast, bool auto)
    {
        string id = SelectedBookId.Value;
        try
        {
            Store.WriteDoc(id, file, content);
            if (file == BookWorkspaceStore.StyleGuideFile)
            {
                var book = Store.LoadBook(id);
                if (book is not null)
                {
                    book.StyleGuide = content;
                    Store.SaveBook(book);
                }
                if (StyleGuideText is not null) StyleGuideText.Value = content.Trim();
            }
            else if (file == BookWorkspaceStore.DeconstructionFile && DeconstructionReportText is not null)
            {
                DeconstructionReportText.Value = content.Trim();
            }
            string title = LoreDocTabs().FirstOrDefault(t => t.File == file)?.Title ?? file;
            string stamp = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            LoreEditNotice.Value = $"{(auto ? "已自动保存" : "已保存")} {stamp}";
            AddLog("success", $"资料库文档已{(auto ? "自动" : "")}保存：{title}（{file}）。");
            if (showToast)
            {
                try { Toasts.Success("文档已保存", $"{title} 已写入 {file}"); } catch { }
            }
            return true;
        }
        catch (Exception ex)
        {
            LoreEditNotice.Value = "保存失败：" + ex.Message;
            AddLog("error", "保存资料库文档失败：" + ex.Message);
            try { Toasts.Error("保存失败", ex.Message); } catch { }
            return false;
        }
    }
}

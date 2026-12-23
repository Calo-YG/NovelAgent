using System;
using System.Diagnostics;
using System.IO;
using AwAUI.UI;
using NovelAgent.Services;

namespace NovelAgent.Components;

/// <summary>作品存储设置：自定义书本默认保存根目录，并把现有作品安全迁移到新目录。</summary>
public sealed partial class StudioState
{
    public State<string> BookRootInput { get; private set; } = null!;

    void InitStorageStates()
    {
        BookRootInput = new State<string>(Store.BooksRoot);
    }

    void ApplyConfiguredBookRoot()
    {
        string configured = (ConfigStore.Config.BooksRoot ?? "").Trim();
        if (configured.Length == 0) return;
        try
        {
            string full = Path.GetFullPath(configured);
            if (!string.Equals(full, Store.BooksRoot, StringComparison.OrdinalIgnoreCase))
                Store.SetRoot(full);
        }
        catch
        {
            // 配置的目录无效时回退到默认目录。
        }
    }

    public string BookRootPath() => Store.BooksRoot;

    public string DefaultBookRootPath() => AppPaths.BooksDir;

    public string BookRootPlaceholder() => AppPaths.BooksDir;

    public bool IsCustomBookRoot() => !string.Equals(NormalizeRoot(Store.BooksRoot), NormalizeRoot(AppPaths.BooksDir), StringComparison.OrdinalIgnoreCase);

    public string BookRootModeText() => IsCustomBookRoot() ? "自定义目录" : "默认目录";

    public void SaveBookRoot()
    {
        if (Busy.Value)
        {
            AddLog("warn", "当前有任务正在进行，完成后再更改作品目录。");
            return;
        }
        string input = (BookRootInput.Value ?? "").Trim().Trim('"');
        if (input.Length == 0)
        {
            BookRootInput.Value = Store.BooksRoot;
            AddLog("warn", "请输入书本保存根目录，或点击「恢复默认」。");
            return;
        }
        if (!Store.TryChangeRoot(input, out string full, out string error))
        {
            AddLog("error", "更改根目录失败：" + error);
            try { Toasts.Error("更改根目录失败", error); } catch { }
            return;
        }
        string defaultFull = NormalizeRoot(AppPaths.BooksDir);
        ConfigStore.Update(c => c.BooksRoot = string.Equals(full, defaultFull, StringComparison.OrdinalIgnoreCase) ? "" : full);
        BookRootInput.Value = Store.BooksRoot;
        RefreshOverviews();
        RefreshBots();
        AddLog("success", $"书本默认保存根目录已设为：{Store.BooksRoot}");
        try { Toasts.Success("已更新作品目录", Store.BooksRoot); } catch { }
    }

    public void ResetBookRoot()
    {
        BookRootInput.Value = AppPaths.BooksDir;
        SaveBookRoot();
    }

    public void OpenBookRootFolder()
    {
        try
        {
            Directory.CreateDirectory(Store.BooksRoot);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Store.BooksRoot + "\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AddLog("warn", "无法打开作品目录：" + ex.Message);
        }
    }

    static string NormalizeRoot(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        catch { return path; }
    }
}

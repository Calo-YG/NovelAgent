using System;
using System.Diagnostics;
using System.IO;

namespace NovelAgent.Services;

public static class AppPaths
{
    public static string RootDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NovelAgent");

    public static string ConfigFile => Path.Combine(RootDir, "config.json");
    public static string StatsFile => Path.Combine(RootDir, "stats.json");
    public static string BooksDir => Path.Combine(RootDir, "books");
    public static string SessionsDir => Path.Combine(RootDir, "sessions");
    public static string UserSkillsDir => Path.Combine(RootDir, "skills");
    public static string BuiltInSkillsDir => Path.Combine(AppContext.BaseDirectory, "Skills");

    /// <summary>导出目录：默认放在「文档\墨语导出」。</summary>
    public static string ExportDir
    {
        get
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrWhiteSpace(docs)) return Path.Combine(RootDir, "exports");
            return Path.Combine(docs, "墨语导出");
        }
    }

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(RootDir);
        Directory.CreateDirectory(BooksDir);
        Directory.CreateDirectory(UserSkillsDir);
    }

    /// <summary>在系统文件管理器中打开目录（Windows 资源管理器 / macOS Finder / Linux 默认文件管理器）。</summary>
    public static void OpenFolder(string dir)
    {
        Directory.CreateDirectory(dir);
        string file;
        if (OperatingSystem.IsWindows()) file = "explorer.exe";
        else if (OperatingSystem.IsMacOS()) file = "open";
        else file = "xdg-open";
        Process.Start(new ProcessStartInfo(file, "\"" + dir + "\"") { UseShellExecute = true });
    }
}

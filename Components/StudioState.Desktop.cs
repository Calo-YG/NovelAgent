using System;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.Platform;
using AwAUI.Shadcn;
using AwAUI.UI;
using NovelAgent.Services;

namespace NovelAgent.Components;

/// <summary>系统托盘、桌面通知与应用内 Toast 提醒。</summary>
public sealed partial class StudioState
{
    public ToastStore Toasts { get; } = new();
    public State<bool> CloseToTray { get; }
    public State<bool> NotifyOnTaskComplete { get; }
    public State<bool> CharacterSelfGrowth { get; }

    TrayIcon? _trayIcon;
    NotificationService? _notifications;
    bool _exiting;
    bool _trayHintShown;

    // ---- 初始化与释放 ----

    void SetupDesktop(PlatformServices? platform)
    {
        if (platform is null) return;

        var notifications = platform.Notifications;
        if (notifications is not null && notifications.IsSupported)
        {
            _notifications = notifications;
            _notifications.Activated += OnNotificationActivated;
        }

        var provider = platform.Tray;
        if (provider is not null && provider.IsSupported)
        {
            try { SetupTray(provider); } catch { _trayIcon = null; }
        }
    }

    void DisposeDesktop()
    {
        try { Agent.Mcp.CloseAllAsync().Wait(1200); } catch { }
        Llm.UsageReported -= OnUsageReported;
        Llm.Diagnostic -= OnLlmDiagnostic;
        if (_notifications is not null)
        {
            _notifications.Activated -= OnNotificationActivated;
            _notifications = null;
        }
        var tray = _trayIcon;
        _trayIcon = null;
        if (tray is not null)
        {
            try { tray.Dispose(); } catch { }
        }
    }

    void SetupTray(TrayIconProvider provider)
    {
        var icon = provider.Create();
        icon.Icon = TrayIconArt.Create();
        icon.ToolTip = TrayTooltip();
        icon.ClickBehavior = TrayIconClickBehavior.ClickOpensActionRightClickOpensMenu;

        var menu = new NativeMenu();
        menu.Items.Add(new NativeMenuItem("显示主窗口", () => PostToUi(ShowMainWindow)));
        menu.Items.Add(new NativeMenuItem("新建会话", () => PostToUi(() =>
        {
            ShowMainWindow();
            NewSession();
        })));
        menu.Items.Add(NativeMenuItem.Separator());
        menu.Items.Add(new NativeMenuItem("退出墨语", () => PostToUi(ExitApp)));
        icon.Menu = menu;

        icon.Clicked += () => PostToUi(ShowMainWindow);
        icon.DoubleClicked += () => PostToUi(ShowMainWindow);

        _trayIcon = icon;
    }

    // ---- 托盘图标 ----

    string TrayTooltip() => Busy.Value ? "墨语 · 正在生成…" : "墨语 · Novel Studio";

    void RefreshTrayTooltip()
    {
        var tray = _trayIcon;
        if (tray is null) return;
        try { tray.ToolTip = TrayTooltip(); } catch { }
    }

    // ---- 主窗口显示 / 隐藏 / 退出 ----

    public void ShowMainWindow()
    {
        var w = _window;
        if (w is null || w.IsClosed) return;
        if (!w.IsVisible) w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
        w.BringToFront();
    }

    public void HideToTray()
    {
        var w = _window;
        if (w is null || _trayIcon is null) return;
        w.Hide();
        if (_trayHintShown) return;
        _trayHintShown = true;
        var svc = _notifications;
        if (svc is not null && svc.IsSupported)
            _ = ShowSystemNotificationAsync(svc, "墨语仍在后台运行", "点击托盘图标可重新打开主窗口，右键托盘图标可退出程序。", true, null, 0);
    }

    void OnWindowClosingRequested(WindowClosingEventArgs e)
    {
        if (_exiting || _trayIcon is null || !CloseToTray.Value) return;
        e.Cancel = true;
        HideToTray();
    }

    public void ExitApp()
    {
        PostToUi(() =>
        {
            if (_exiting) return;
            _exiting = true;
            SaveCurrentSession();
            DisposeDesktop();
            var lifetime = Application.Current?.Lifetime;
            if (lifetime is not null)
            {
                lifetime.Shutdown(0);
                return;
            }
            _window?.Close();
        });
    }

    // ---- 设置开关 ----

    public void SetCloseToTray(bool value)
    {
        CloseToTray.Value = value;
        ConfigStore.Update(c => c.CloseToTray = value);
        try { Toasts.Info(value ? "已开启：关闭窗口时最小化到系统托盘" : "已关闭：关闭窗口将直接退出程序"); } catch { }
    }

    public void SetNotifyOnTaskComplete(bool value)
    {
        NotifyOnTaskComplete.Value = value;
        ConfigStore.Update(c => c.NotifyOnTaskComplete = value);
        try { Toasts.Info(value ? "已开启：任务完成通知提醒" : "已关闭：任务完成通知提醒"); } catch { }
    }

    public void SetCharacterSelfGrowth(bool value)
    {
        CharacterSelfGrowth.Value = value;
        ConfigStore.Update(c => c.CharacterSelfGrowth = value);
        try { Toasts.Info(value ? "已开启：人物自生长" : "已关闭：人物自生长"); } catch { }
    }

    // ---- 任务完成通知 ----

    void NotifyTaskDone(bool ok, string taskName, string detail, string? bookId = null, int chapter = 0)
    {
        if (!NotifyOnTaskComplete.Value) return;
        string title = (ok ? "任务完成 · " : "任务失败 · ") + taskName;
        string body = string.IsNullOrWhiteSpace(detail) ? taskName : detail;
        PostToUi(() =>
        {
            try
            {
                if (ok) Toasts.Success(title, body);
                else Toasts.Error(title, body);
            }
            catch { }

            var svc = _notifications;
            if (svc is null || !svc.IsSupported) return;
            bool foreground = _window is not null && _window.IsVisible && _window.IsActive;
            if (foreground) return;
            _ = ShowSystemNotificationAsync(svc, title, body, ok, bookId, chapter);
        });
    }

    static async Task ShowSystemNotificationAsync(NotificationService svc, string title, string body, bool ok, string? bookId, int chapter)
    {
        try
        {
            var request = new NotificationRequest
            {
                Title = title,
                Subtitle = "墨语 · Novel Studio",
                Body = body,
                Urgency = ok ? NotificationUrgency.Normal : NotificationUrgency.Critical,
                Payload = string.IsNullOrWhiteSpace(bookId) ? null : bookId + "|" + chapter,
            };
            await svc.ShowAsync(request);
        }
        catch { }
    }

    void OnNotificationActivated(NotificationActivatedEventArgs e)
    {
        PostToUi(() =>
        {
            ShowMainWindow();
            string payload = e.Payload ?? "";
            int sep = payload.IndexOf('|');
            string bookId = sep < 0 ? payload : payload.Substring(0, sep);
            string chapterText = sep < 0 ? "" : payload.Substring(sep + 1);
            if (string.IsNullOrWhiteSpace(bookId)) return;
            if (bookId != SelectedBookId.Value && Store.BookExists(bookId)) SelectBook(bookId);
            if (int.TryParse(chapterText, out int chapter) && chapter > 0) SelectChapter(chapter);
            GoWorkspace();
        });
    }
}

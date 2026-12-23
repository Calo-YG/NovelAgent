using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwAUI.Shadcn;
using AwAUI.Threading;
using AwAUI.UI;
using NovelAgent.Models;
using NovelAgent.Services;

namespace NovelAgent.Components;

/// <summary>
/// 墨语工作台的共享状态与命令中心：所有 UI 组件通过它读取响应式状态、触发业务操作。
/// </summary>
public sealed partial class StudioState
{
    // ---- 服务（由依赖注入容器提供） ----
    public AppConfigStore ConfigStore { get; }
    public BookWorkspaceStore Store { get; }
    public ChapterFileService Chapters { get; }
    public MemoryStore Memory { get; }
    public LlmService Llm { get; }
    public NovelPipeline Pipeline { get; }
    public ChatAgentService Agent { get; }
    public StyleTrainingService StyleTrainer { get; }
    public BookDeconstructionService Deconstructor { get; }
    public SelfCheckService SelfChecker { get; }
    public WebBookExploreService BookExplorer { get; internal set; }
    public SkillRegistry Skills { get; }
    public SessionHistoryStore Sessions { get; }
    public BookOverviewFactory OverviewFactory { get; }
    public BookExportService Exporter { get; }
    public ChapterFilterService Filters { get; }
    public WorkspaceLayout Layout { get; }

    // ---- 界面状态 ----
    public State<List<Book>> Books { get; }
    public State<List<BookOverview>> Overviews { get; }
    public State<string> SelectedBookId { get; }
    public State<List<ChapterFileInfo>> ChaptersList { get; }
    public State<int> SelectedChapterNumber { get; }
    public State<string> ChapterTitle { get; }
    public State<string> ChapterContent { get; }
    public State<ChapterStatus> ChapterStatus { get; }
    public State<AuditResult?> ChapterAudit { get; }
    public State<BookStats?> Stats { get; }
    public State<string> Instruction { get; }
    public State<string> NewBookTitle { get; }
    public State<string> NewBookPremise { get; }
    public State<string> NewBookGenre { get; }
    public State<string> NewBookTargetChapters { get; }
    public State<string> NewBookWordsPerChapter { get; }
    public State<string> NewBookTotalWords { get; }
    public State<bool> ShowTargetEditor { get; }
    public State<string> EditTargetChapters { get; }
    public State<string> EditTargetWordsPerChapter { get; }
    public State<string> EditTargetTotalWords { get; }
    public State<string> ConfirmDeleteBookId { get; }
    public State<bool> ShowNewBook { get; }
    public State<bool> Busy { get; }
    public State<int> Percent { get; }
    public State<string> RunStatus { get; }
    public State<string> UsageSummary { get; }
    public State<string> ActiveTab { get; }
    public State<string> WorkspacePane { get; }
    public State<string> LoreTab { get; }
    public State<int> LoreDocIndex { get; }
    public State<string> CommandInput { get; }
    public State<List<ChatLine>> Chat { get; }
    public State<List<ChatSessionRecord>> SessionList { get; }
    public State<bool> ShowSessions { get; }
    public State<string> CurrentSessionId { get; }
    public State<MemoryBundle> Bundle { get; }
    public State<int> StepIndex { get; }

    // ---- 流式输出 ----
    public State<string> StreamText { get; }
    public State<string> StreamThinking { get; }
    public State<string> StreamLabel { get; }
    public State<bool> Streaming { get; }
    public State<int> ExpandedThinkingId { get; }
    readonly StringBuilder _streamBuf = new();
    readonly StringBuilder _streamThinkBuf = new();
    readonly object _streamLock = new();
    CancellationTokenSource? _agentCts;
    IDispatcher? _dispatcher;
    UIRoot? _root;
    bool _streamFlushQueued;
    long _lastStreamFlushMs;

    // ---- 主题 ----
    public State<bool> Dark { get; }

    // ---- 自绘标题栏窗口控制 ----
    public State<bool> WindowMaximized { get; }
    Window? _window;

    // ---- 多模型 API 设置 ----
    public State<List<LlmConfig>> Profiles { get; }
    public State<string> ActiveProfileId { get; }
    public State<bool> EditorOpen { get; }
    public State<string> EditingProfileId { get; }
    public State<string> EditName { get; }
    public State<string> EditProvider { get; }
    public State<string> EditBaseUrl { get; }
    public State<string> EditApiKey { get; }
    public State<string> EditModel { get; }
    public State<string> EditTemperature { get; }
    public State<string> EditMaxTokens { get; }
    public State<string> EditCatalogProvider { get; }
    public State<string> EditContextWindow { get; }
    public State<bool> EditReasoning { get; }
    public State<string> EditReasoningEffort { get; }
    public State<string> EditMaxRetries { get; }
    public State<string> EditCacheRetention { get; }
    public State<bool> Testing { get; }
    public State<string> TestResult { get; }

    // ---- 创作台三栏宽度（百分比，持久化在 WorkspaceLayout 中） ----
    public double WorkspaceSidebarSize => Layout.SidebarSize;
    public double WorkspaceMiddleSize => Layout.MiddleSize;
    public double WorkspaceChatSize => Layout.ChatSize;

    public void OnWorkspacePanelResize(int index, double size) => Layout.Resize(index, size);

    public void OnWorkspaceDragEnd(bool dragging) => Layout.SetDragging(dragging);

    int _chatSeq;
    readonly LlmUsage _sessionUsage = new();
    public LlmUsage SessionUsage => _sessionUsage;
    ChatSessionRecord? _session;
    bool _sessionDirty;
    bool _suppressSessionSave;

    public StudioState(
        AppConfigStore configStore,
        BookWorkspaceStore store,
        ChapterFileService chapters,
        MemoryStore memory,
        LlmService llm,
        NovelPipeline pipeline,
        ChatAgentService agent,
        StyleTrainingService styleTrainer,
        BookDeconstructionService deconstructor,
        SelfCheckService selfChecker,
        WebBookExploreService bookExplorer,
        SkillRegistry skills,
        SessionHistoryStore sessions,
        BookSearchService bookSearch,
        WritingStatsStore writingStats,
        BookOverviewFactory overviewFactory,
        BookExportService exporter,
        ChapterFilterService filters,
        WorkspaceLayout layout)
    {
        ConfigStore = configStore;
        Store = store;
        Chapters = chapters;
        Memory = memory;
        Llm = llm;
        Pipeline = pipeline;
        Agent = agent;
        StyleTrainer = styleTrainer;
        Deconstructor = deconstructor;
        SelfChecker = selfChecker;
        BookExplorer = bookExplorer;
        Skills = skills;
        Sessions = sessions;
        BookSearch = bookSearch;
        WritingStats = writingStats;
        OverviewFactory = overviewFactory;
        Exporter = exporter;
        Filters = filters;
        Layout = layout;
        InitToolStates();
        InitBotStates();
        InitUiStates();
        InitLoreEditStates();
        ApplyConfiguredBookRoot();
        InitStorageStates();
        InitSkillStates();
        InitStyleStates();
        InitDeconstructionStates();
        InitSelfCheckStates();
        InitExploreStates();
        Llm.UsageReported += OnUsageReported;
        Llm.Diagnostic += OnLlmDiagnostic;

        Books = new State<List<Book>>(Store.ListBooks());
        Overviews = new State<List<BookOverview>>(new List<BookOverview>());
        SelectedBookId = new State<string>("");
        ChaptersList = new State<List<ChapterFileInfo>>(new List<ChapterFileInfo>());
        SelectedChapterNumber = new State<int>(0);
        ChapterTitle = new State<string>("");
        ChapterContent = new State<string>("");
        ChapterStatus = new State<ChapterStatus>(Models.ChapterStatus.Draft);
        ChapterAudit = new State<AuditResult?>((AuditResult?)null);
        Stats = new State<BookStats?>((BookStats?)null);
        Instruction = new State<string>("");
        NewBookTitle = new State<string>("");
        NewBookPremise = new State<string>("");
        NewBookGenre = new State<string>("xuanhuan");
        NewBookTargetChapters = new State<string>("100");
        NewBookWordsPerChapter = new State<string>("3000");
        NewBookTotalWords = new State<string>("300000");
        ShowTargetEditor = new State<bool>(false);
        EditTargetChapters = new State<string>("");
        EditTargetWordsPerChapter = new State<string>("");
        EditTargetTotalWords = new State<string>("");
        ConfirmDeleteBookId = new State<string>("");
        ShowNewBook = new State<bool>(false);
        Busy = new State<bool>(false);
        Percent = new State<int>(0);
        RunStatus = new State<string>("就绪");
        UsageSummary = new State<string>("");
        ActiveTab = new State<string>("dashboard");
        WorkspacePane = new State<string>("text");
        LoreTab = new State<string>("docs");
        LoreDocIndex = new State<int>(0);
        CommandInput = new State<string>("");
        Chat = new State<List<ChatLine>>(new List<ChatLine>());
        SessionList = new State<List<ChatSessionRecord>>(new List<ChatSessionRecord>());
        ShowSessions = new State<bool>(false);
        CurrentSessionId = new State<string>("");
        Bundle = new State<MemoryBundle>(new MemoryBundle());
        StepIndex = new State<int>(-1);
        StreamText = new State<string>("");
        StreamThinking = new State<string>("");
        StreamLabel = new State<string>("");
        Streaming = new State<bool>(false);
        ExpandedThinkingId = new State<int>(-1);
        Dark = new State<bool>(ConfigStore.Config.Theme == "dark");
        WindowMaximized = new State<bool>(false);
        CloseToTray = new State<bool>(ConfigStore.Config.CloseToTray);
        NotifyOnTaskComplete = new State<bool>(ConfigStore.Config.NotifyOnTaskComplete);
        CharacterSelfGrowth = new State<bool>(ConfigStore.Config.CharacterSelfGrowth);

        Profiles = new State<List<LlmConfig>>(new List<LlmConfig>());
        ActiveProfileId = new State<string>("");
        EditorOpen = new State<bool>(false);
        EditingProfileId = new State<string>("");
        EditName = new State<string>("");
        EditProvider = new State<string>("OpenAiCompatible");
        EditBaseUrl = new State<string>("");
        EditApiKey = new State<string>("");
        EditModel = new State<string>("");
        EditTemperature = new State<string>("0.8");
        EditMaxTokens = new State<string>("4096");
        EditCatalogProvider = new State<string>("");
        EditContextWindow = new State<string>("");
        EditReasoning = new State<bool>(false);
        EditReasoningEffort = new State<string>("medium");
        EditMaxRetries = new State<string>("2");
        EditCacheRetention = new State<string>("");
        Testing = new State<bool>(false);
        TestResult = new State<string>("");

        RefreshProfiles();
        RefreshOverviews();
        RefreshSessions();
        AddLog("info", "欢迎使用墨语 · Novel Studio。工作台汇总了全部作品，点击任意作品即可进入写作。");

        var last = ConfigStore.Config.LastBookId;
        if (!string.IsNullOrWhiteSpace(last) && Store.BookExists(last))
            SelectBook(last);
    }

    void OnUsageReported(LlmUsage usage)
    {
        if (usage is null) return;
        _sessionUsage.Add(usage);
        string text = _sessionUsage.TotalText();
        PostToUi(() => UsageSummary.Value = text);
    }

    void OnLlmDiagnostic(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        PostToUi(() => AddLog("warn", "LLM 诊断：" + message));
    }

    /// <summary>由主页面在挂载时调用：绑定 UI 根与调度器，并应用主题。</summary>
    public void Attach(UIRoot? root)
    {
        _root = root;
        _dispatcher = Reactive.CurrentThreadDispatcher ?? Reactive.DefaultDispatcher;
        BindWindow(root?.Host?.TopLevel);
        SetupDesktop(root?.Platform ?? Application.Current?.Platform);
        ApplyTheme();
    }

    void BindWindow(Window? window)
    {
        if (ReferenceEquals(_window, window)) return;
        if (_window is not null)
        {
            _window.StateChanged -= OnWindowStateChanged;
            _window.ClosingRequested -= OnWindowClosingRequested;
            _window.Closed -= OnWindowClosed;
        }
        _window = window;
        if (_window is not null)
        {
            _window.StateChanged += OnWindowStateChanged;
            _window.ClosingRequested += OnWindowClosingRequested;
            _window.Closed += OnWindowClosed;
            WindowMaximized.Value = _window.IsMaximized;
        }
    }

    void OnWindowClosed(Window window)
    {
        DisposeDesktop();
    }

    void OnWindowStateChanged(Window window)
    {
        bool maximized = window.IsMaximized;
        PostToUi(() => WindowMaximized.Value = maximized);
    }

    public void MinimizeWindow() => _window?.Minimize();

    public void ToggleMaximizeWindow()
    {
        if (_window is null) return;
        _window.ToggleMaximize();
        WindowMaximized.Value = _window.IsMaximized;
    }

    public void CloseWindow() => _window?.Close();

    void ApplyTheme()
    {
        if (_root is not null) ShadcnTheme.SetDark(_root, Dark.Value);
    }

    // ---- 导航与加载 ----

    public void SelectBook(string id) => OpenBookCore(id, loadSession: true);

    void OpenBookCore(string id, bool loadSession)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        var book = Store.LoadBook(id);
        if (book is null) return;
        if (id != SelectedBookId.Value && !CommitLoreEditIfDirty()) return;
        SaveCurrentSession();
        CancelLoreEdit();
        SelectedBookId.Value = id;
        ConfigStore.Update(c => c.LastBookId = id);
        WorkspacePane.Value = "text";
        LoreTab.Value = "docs";
        LoreDocIndex.Value = 0;
        CommandInput.Value = "";
        ShowTargetEditor.Value = false;
        SelectedChapterNumber.Value = 0;
        ChapterTitle.Value = "";
        ChapterContent.Value = "";
        ChapterStatus.Value = Models.ChapterStatus.Draft;
        ChapterAudit.Value = null;
        if (ShowSearch is not null)
        {
            ShowSearch.Value = false;
            ShowHistory.Value = false;
            SearchQuery.Value = "";
            SearchResults.Value = new List<SearchHit>();
            ChapterFilter.Value = "all";
        }
        ReloadChapters();
        RefreshBots();
        RefreshStyleState(resetInputs: true);
        RefreshDeconstructionState(resetInputs: true);
        var chapters = ChaptersList.Value;
        if (chapters.Count > 0) LoadChapterIntoEditor(chapters[chapters.Count - 1].Number);
        ResetChat();
        if (loadSession) RestoreLatestSessionForBook(id, book.Title);
    }

    public void OpenBook(string id)
    {
        SelectBook(id);
        GoWorkspace();
    }

    public void SelectChapter(int number)
    {
        if (number <= 0) return;
        if (!LoadChapterIntoEditor(number)) return;
        ActiveTab.Value = "workspace";
        WorkspacePane.Value = "text";
    }

    bool LoadChapterIntoEditor(int number)
    {
        if (number <= 0) return false;
        var id = SelectedBookId.Value;
        if (string.IsNullOrWhiteSpace(id)) return false;
        var chapter = Chapters.ReadChapter(id, number);
        if (chapter is null) return false;
        SelectedChapterNumber.Value = number;
        ChapterTitle.Value = chapter.Title;
        ChapterContent.Value = chapter.Content;
        ChapterStatus.Value = chapter.Status;
        ChapterAudit.Value = Store.ReadAudit(id, number);
        if (ShowChapterSummary is not null)
        {
            ShowChapterSummary.Value = false;
            ShowChapterAudit.Value = false;
        }
        if (Snapshots is not null) RefreshSnapshots();
        return true;
    }

    public void ReloadBooks() => RefreshOverviews();

    public void ReloadChapters()
    {
        var id = SelectedBookId.Value;
        ChaptersList.Value = string.IsNullOrWhiteSpace(id)
            ? new List<ChapterFileInfo>()
            : Chapters.ListChapters(id);
        int selected = SelectedChapterNumber.Value;
        if (selected > 0 && !ChaptersList.Value.Any(c => c.Number == selected))
        {
            SelectedChapterNumber.Value = 0;
            ChapterTitle.Value = "";
            ChapterContent.Value = "";
            ChapterStatus.Value = Models.ChapterStatus.Draft;
            ChapterAudit.Value = null;
            if (ChaptersList.Value.Count > 0)
                LoadChapterIntoEditor(ChaptersList.Value[ChaptersList.Value.Count - 1].Number);
        }
        RefreshStats();
        RefreshBundle();
        RefreshOverviews();
        if (Snapshots is not null) RefreshSnapshots();
    }

    /// <summary>重新汇总所有作品，刷新工作台的书籍卡片与全局统计。</summary>
    public void RefreshOverviews()
    {
        var books = Store.ListBooks();
        Books.Value = books;
        var list = new List<BookOverview>(books.Count);
        foreach (var b in books) list.Add(OverviewFactory.Build(b, SelectedBookId.Value));
        Overviews.Value = list;
    }

    public void RefreshDashboard()
    {
        RefreshOverviews();
        RefreshWritingStats();
        AddLog("info", $"工作台已刷新，共 {Overviews.Value.Count} 部作品。");
    }

    void RefreshBundle()
    {
        var id = SelectedBookId.Value;
        Bundle.Value = string.IsNullOrWhiteSpace(id) ? new MemoryBundle() : Memory.Load(id);
    }

    void RefreshStats()
    {
        var id = SelectedBookId.Value;
        Stats.Value = string.IsNullOrWhiteSpace(id) ? null : Pipeline.GetStats(id);
    }

    public void GoDashboard()
    {
        if (!CommitLoreEditIfDirty()) return;
        ActiveTab.Value = "dashboard";
    }

    public void GoWorkspace()
    {
        if (!CommitLoreEditIfDirty()) return;
        if (RequireBook()) ActiveTab.Value = "workspace";
    }

    public void GoSkills()
    {
        if (!CommitLoreEditIfDirty()) return;
        ActiveTab.Value = "skills";
    }

    public void GoSettings()
    {
        if (!CommitLoreEditIfDirty()) return;
        RefreshWritingStats();
        ActiveTab.Value = "settings";
    }

    bool RequireBook()
    {
        if (HasBook()) return true;
        AddLog("warn", "请先在工作台选择或新建一部作品。");
        ActiveTab.Value = "dashboard";
        return false;
    }

    public void ToggleDark()
    {
        Dark.Value = !Dark.Value;
        ApplyTheme();
        ConfigStore.Config.Theme = Dark.Value ? "dark" : "light";
        ConfigStore.Save();
        AddLog("info", Dark.Value ? "已切换到深色模式" : "已切换到浅色模式");
    }

    // ---- 作品操作 ----

    public void CreateBook()
    {
        var title = NewBookTitle.Value.Trim();
        if (title.Length == 0)
        {
            AddLog("warn", "请先填写书名。");
            return;
        }
        int target = ParseTargetInt(NewBookTargetChapters.Value, Book.DefaultTargetChapterCount, 1, 10000);
        int wordsPerChapter = ParseTargetInt(NewBookWordsPerChapter.Value, Book.DefaultWordsPerChapter, 1, 100000);
        if (!TryParsePositiveInt(NewBookWordsPerChapter.Value, out _) && TryParsePositiveLong(NewBookTotalWords.Value, out long totalInput))
            wordsPerChapter = Math.Clamp((int)Math.Round(totalInput / (double)target), 1, 100000);
        long totalWords = (long)target * wordsPerChapter;
        var book = new Book
        {
            Title = title,
            Premise = NewBookPremise.Value.Trim(),
            Genre = string.IsNullOrWhiteSpace(NewBookGenre.Value) ? "xuanhuan" : NewBookGenre.Value,
            TargetChapterCount = target,
            WordsPerChapter = wordsPerChapter,
            CreatedAt = JsonUtil.Now(),
            UpdatedAt = JsonUtil.Now(),
        };
        Store.CreateBook(book);
        ResetNewBookForm();
        ShowNewBook.Value = false;
        RefreshOverviews();
        OpenBook(book.Id);
        AddLog("success", $"已创建《{title}》：全书 {target} 章，每章约 {BookOverviewFactory.FormatNumber(wordsPerChapter)} 字，预计 {BookOverviewFactory.FormatWordCount(totalWords)}。");
    }

    public void SetNewBookTargetChapters(string? value)
    {
        NewBookTargetChapters.Value = value ?? "";
        SyncNewBookTotalFromParts();
    }

    public void SetNewBookWordsPerChapter(string? value)
    {
        NewBookWordsPerChapter.Value = value ?? "";
        SyncNewBookTotalFromParts();
    }

    public void SetNewBookTotalWords(string? value)
    {
        NewBookTotalWords.Value = value ?? "";
        if (TryParsePositiveInt(NewBookTargetChapters.Value, out int chapters) && TryParsePositiveLong(value, out long total))
        {
            int wordsPerChapter = Math.Clamp((int)Math.Round(total / (double)chapters), 1, 100000);
            NewBookWordsPerChapter.Value = wordsPerChapter.ToString(CultureInfo.InvariantCulture);
        }
    }

    void SyncNewBookTotalFromParts()
    {
        if (!TryParsePositiveInt(NewBookTargetChapters.Value, out int chapters)) return;
        if (!TryParsePositiveInt(NewBookWordsPerChapter.Value, out int wordsPerChapter)) return;
        NewBookTotalWords.Value = ((long)Math.Min(chapters, 10000) * Math.Min(wordsPerChapter, 100000)).ToString(CultureInfo.InvariantCulture);
    }

    public void ToggleTargetEditor()
    {
        if (ShowTargetEditor.Value)
        {
            ShowTargetEditor.Value = false;
            return;
        }
        var b = CurrentBook();
        if (b is null)
        {
            AddLog("warn", "请先选择一部作品。");
            return;
        }
        int chapters = b.EffectiveTargetChapterCount;
        int wordsPerChapter = b.EffectiveWordsPerChapter;
        EditTargetChapters.Value = chapters.ToString(CultureInfo.InvariantCulture);
        EditTargetWordsPerChapter.Value = wordsPerChapter.ToString(CultureInfo.InvariantCulture);
        EditTargetTotalWords.Value = ((long)chapters * wordsPerChapter).ToString(CultureInfo.InvariantCulture);
        ShowTargetEditor.Value = true;
    }

    public void CancelTargetEditor() => ShowTargetEditor.Value = false;

    public void SetTargetChapters(string? value)
    {
        EditTargetChapters.Value = value ?? "";
        SyncTargetTotalFromParts();
    }

    public void SetTargetWordsPerChapter(string? value)
    {
        EditTargetWordsPerChapter.Value = value ?? "";
        SyncTargetTotalFromParts();
    }

    public void SetTargetTotalWords(string? value)
    {
        EditTargetTotalWords.Value = value ?? "";
        if (TryParsePositiveInt(EditTargetChapters.Value, out int chapters) && TryParsePositiveLong(value, out long total))
        {
            int wordsPerChapter = Math.Clamp((int)Math.Round(total / (double)chapters), 1, 100000);
            EditTargetWordsPerChapter.Value = wordsPerChapter.ToString(CultureInfo.InvariantCulture);
        }
    }

    void SyncTargetTotalFromParts()
    {
        if (!TryParsePositiveInt(EditTargetChapters.Value, out int chapters)) return;
        if (!TryParsePositiveInt(EditTargetWordsPerChapter.Value, out int wordsPerChapter)) return;
        EditTargetTotalWords.Value = ((long)Math.Min(chapters, 10000) * Math.Min(wordsPerChapter, 100000)).ToString(CultureInfo.InvariantCulture);
    }

    public void SaveBookTargets()
    {
        var id = SelectedBookId.Value;
        var book = string.IsNullOrWhiteSpace(id) ? null : Store.LoadBook(id);
        if (book is null)
        {
            ShowTargetEditor.Value = false;
            AddLog("warn", "请先选择一部作品。");
            return;
        }
        if (!TryParsePositiveInt(EditTargetChapters.Value, out int chapters) ||
            !TryParsePositiveInt(EditTargetWordsPerChapter.Value, out int wordsPerChapter))
        {
            AddLog("warn", "请填写有效的全书章节数量与每章大概字数。");
            return;
        }
        chapters = Math.Clamp(chapters, 1, 10000);
        wordsPerChapter = Math.Clamp(wordsPerChapter, 1, 100000);
        book.TargetChapterCount = chapters;
        book.WordsPerChapter = wordsPerChapter;
        Store.SaveBook(book);
        ShowTargetEditor.Value = false;
        RefreshOverviews();
        long totalWords = (long)chapters * wordsPerChapter;
        AddLog("success", $"已更新《{book.Title}》创作目标：全书 {chapters} 章，每章约 {BookOverviewFactory.FormatNumber(wordsPerChapter)} 字，预计 {BookOverviewFactory.FormatWordCount(totalWords)}。");
    }

    static int ParseTargetInt(string? raw, int fallback, int min, int max)
    {
        if (int.TryParse((raw ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value > 0)
            return Math.Clamp(value, min, max);
        return fallback;
    }

    static bool TryParsePositiveInt(string? raw, out int value)
    {
        value = 0;
        return int.TryParse((raw ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value > 0;
    }

    static bool TryParsePositiveLong(string? raw, out long value)
    {
        value = 0;
        return long.TryParse((raw ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value > 0;
    }

    public void ToggleNewBook()
    {
        if (ShowNewBook.Value)
        {
            ResetNewBookForm();
            ShowNewBook.Value = false;
            return;
        }
        ShowNewBook.Value = true;
    }

    void ResetNewBookForm()
    {
        NewBookTitle.Value = "";
        NewBookPremise.Value = "";
        NewBookGenre.Value = "xuanhuan";
        NewBookTargetChapters.Value = "100";
        NewBookWordsPerChapter.Value = "3000";
        NewBookTotalWords.Value = "300000";
    }

    public void RequestDeleteBook(string id)
    {
        ConfirmDeleteBookId.Value = id;
    }

    public void CancelDeleteBook() => ConfirmDeleteBookId.Value = "";

    public bool IsConfirmingDelete(string id) => id.Length > 0 && ConfirmDeleteBookId.Value == id;

    public void DeleteBook(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        var book = Store.LoadBook(id);
        if (book is null)
        {
            ConfirmDeleteBookId.Value = "";
            return;
        }
        Store.DeleteBook(id);
        Sessions.DeleteForBook(id);
        ConfirmDeleteBookId.Value = "";
        if (SelectedBookId.Value == id)
        {
            CancelLoreEdit();
            SelectedBookId.Value = "";
            ShowTargetEditor.Value = false;
            SelectedChapterNumber.Value = 0;
            ChapterTitle.Value = "";
            ChapterContent.Value = "";
            ChapterStatus.Value = Models.ChapterStatus.Draft;
            ChapterAudit.Value = null;
            ChaptersList.Value = new List<ChapterFileInfo>();
            Stats.Value = null;
            Bundle.Value = new MemoryBundle();
            ConfigStore.Update(c => c.LastBookId = "");
            ResetChat();
            CommandInput.Value = "";
            if (ActiveTab.Value is "workspace" or "style" or "deconstruct") ActiveTab.Value = "dashboard";
        }
        RefreshOverviews();
        RefreshBots();
        if (IsStyleTab()) RefreshStyleState(resetInputs: true);
        if (IsDeconstructTab()) RefreshDeconstructionState(resetInputs: true);
        RefreshSessions();
        AddLog("success", $"已删除《{book.Title}》及其全部章节与设定。");
    }

    // ---- 章节操作 ----

    public void SaveChapterContent()
    {
        var id = SelectedBookId.Value;
        int number = SelectedChapterNumber.Value;
        if (string.IsNullOrWhiteSpace(id) || number <= 0)
        {
            AddLog("warn", "请先选择章节。");
            return;
        }
        var chapter = Chapters.ReadChapter(id, number);
        if (chapter is null)
        {
            AddLog("warn", "章节不存在。");
            return;
        }
        string title = ChapterTitle.Value.Trim();
        int before = chapter.WordCount;
        if (title.Length > 0) chapter.Title = title;
        chapter.Content = ChapterContent.Value;
        Chapters.SaveChapter(id, chapter);
        ReloadChapters();
        TrackWords(CurrentWordCount() - before);
        AddLog("success", $"第 {number} 章已保存。");
    }

    public void ApproveChapter()
    {
        var id = SelectedBookId.Value;
        int number = SelectedChapterNumber.Value;
        if (string.IsNullOrWhiteSpace(id) || number <= 0)
        {
            AddLog("warn", "请先选择章节。");
            return;
        }
        var chapter = Chapters.ReadChapter(id, number);
        if (chapter is null)
        {
            AddLog("warn", "章节不存在。");
            return;
        }
        int before = chapter.WordCount;
        chapter.Content = ChapterContent.Value;
        chapter.Status = Models.ChapterStatus.Approved;
        Chapters.SaveChapter(id, chapter);
        ChapterStatus.Value = Models.ChapterStatus.Approved;
        ReloadChapters();
        TrackWords(CurrentWordCount() - before);
        AddLog("success", $"第 {number} 章已批准。");
    }

    // ---- 流水线操作 ----

    public async void RunFullPipeline()
    {
        if (!EnsureBook() || !TryBegin()) return;
        var id = SelectedBookId.Value;
        bool ok = false;
        int chapterNo = SelectedChapterNumber.Value;
        string detail = "";
        int beforeWords = WordsOfChapter(id, Chapters.GetNextChapterNumber(id));
        try
        {
            AddLog("stage", "全流程启动：Architect → Writer → Validator → Auditor → Reviser → Memory");
            var result = await Pipeline.RunChapterAsync(id, null, null, Instruction.Value.Trim(), MakeProgress(), stream: OnStreamEvent);
            chapterNo = result.ChapterNumber;
            foreach (var line in result.Log) AddLog("info", line);
            if (result.Audit is not null)
                AddLog(result.Audit.Score >= 80 ? "success" : "warn",
                    $"审校得分 {result.Audit.Score}（致命 {result.Audit.CriticalCount} · 严重 {result.Audit.MajorCount} · 轻微 {result.Audit.MinorCount}）");
            if (!string.IsNullOrWhiteSpace(result.Error)) AddLog("error", result.Error);
            if (result.AwaitingReview) AddLog("success", $"第 {result.ChapterNumber} 章已生成，等待人工审阅。");
            Instruction.Value = "";
            ReloadChapters();
            SelectChapter(result.ChapterNumber);
            TrackWords(WordsOfChapter(id, result.ChapterNumber) - beforeWords);
            ok = string.IsNullOrWhiteSpace(result.Error);
            detail = ok
                ? (result.Audit is not null
                    ? $"第 {result.ChapterNumber} 章已生成，审校 {result.Audit.Score} 分。"
                    : $"第 {result.ChapterNumber} 章已生成。")
                : result.Error!;
        }
        catch (Exception ex)
        {
            AddLog("error", "生成失败：" + ex.Message);
            detail = ex.Message;
        }
        finally
        {
            EndTask();
            NotifyTaskDone(ok, "生成下一章", detail, id, chapterNo);
        }
    }

    public async void WriteChapter()
    {
        if (!EnsureBook() || !TryBegin()) return;
        var id = SelectedBookId.Value;
        bool ok = false;
        int chapterNo = SelectedChapterNumber.Value;
        string detail = "";
        int beforeWords = WordsOfChapter(id, Chapters.GetNextChapterNumber(id));
        try
        {
            var result = await Pipeline.WriteChapterAsync(id, null, null, Instruction.Value.Trim(), MakeProgress(), stream: OnStreamEvent);
            chapterNo = result.ChapterNumber;
            foreach (var line in result.Log) AddLog("info", line);
            if (result.Validation is not null)
                AddLog("info", $"确定性校验：{result.Validation.Issues.Count} 条问题（错误 {result.Validation.ErrorCount}）");
            Instruction.Value = "";
            ReloadChapters();
            SelectChapter(result.ChapterNumber);
            TrackWords(WordsOfChapter(id, result.ChapterNumber) - beforeWords);
            ok = true;
            detail = $"第 {result.ChapterNumber} 章草稿已生成。";
        }
        catch (Exception ex)
        {
            AddLog("error", "写作失败：" + ex.Message);
            detail = ex.Message;
        }
        finally
        {
            EndTask();
            NotifyTaskDone(ok, "仅写作", detail, id, chapterNo);
        }
    }

    public async void AuditChapter()
    {
        if (!EnsureBook() || !EnsureChapter() || !TryBegin()) return;
        var id = SelectedBookId.Value;
        int number = SelectedChapterNumber.Value;
        bool ok = false;
        string detail = "";
        try
        {
            var audit = await Pipeline.AuditChapterAsync(id, number, MakeProgress(), stream: OnStreamEvent);
            ChapterAudit.Value = audit;
            var chapter = Chapters.ReadChapter(id, number);
            if (chapter is not null) ChapterStatus.Value = chapter.Status;
            ReloadChapters();
            AddLog(audit.Score >= 80 ? "success" : "warn", $"审校完成：{audit.Score} 分");
            ok = true;
            detail = $"第 {number} 章审校完成，得分 {audit.Score} 分。";
        }
        catch (Exception ex)
        {
            AddLog("error", "审校失败：" + ex.Message);
            detail = ex.Message;
        }
        finally
        {
            EndTask();
            NotifyTaskDone(ok, "审校当前章", detail, id, number);
        }
    }

    public async void ReviseChapter()
    {
        if (!EnsureBook() || !EnsureChapter() || !TryBegin()) return;
        var id = SelectedBookId.Value;
        int number = SelectedChapterNumber.Value;
        bool ok = false;
        string detail = "";
        int beforeWords = WordsOfChapter(id, number);
        try
        {
            var rev = await Pipeline.ReviseChapterAsync(id, number, RevisionMode.SpotFix, Instruction.Value.Trim(), MakeProgress(), stream: OnStreamEvent);
            AddLog(rev.Accepted ? "success" : "warn",
                $"{rev.Notes}（AI 痕迹 {rev.OriginalMarkers} → {rev.RevisedMarkers}）");
            if (rev.Accepted)
            {
                ChapterContent.Value = rev.RevisedContent;
                ChapterStatus.Value = Models.ChapterStatus.Revised;
                ReloadChapters();
                TrackWords(WordsOfChapter(id, number) - beforeWords);
            }
            Instruction.Value = "";
            ok = true;
            detail = rev.Accepted ? $"第 {number} 章修订已采纳。" : $"第 {number} 章修订未采纳。";
        }
        catch (Exception ex)
        {
            AddLog("error", "修订失败：" + ex.Message);
            detail = ex.Message;
        }
        finally
        {
            EndTask();
            NotifyTaskDone(ok, "修订当前章", detail, id, number);
        }
    }

    public async void ExtractMemory()
    {
        if (!EnsureBook() || !EnsureChapter() || !TryBegin()) return;
        var id = SelectedBookId.Value;
        int number = SelectedChapterNumber.Value;
        bool ok = false;
        string detail = "";
        try
        {
            await Pipeline.ExtractMemoryAsync(id, number, MakeProgress(), stream: OnStreamEvent);
            RefreshStats();
            AddLog("success", $"第 {number} 章记忆已抽取并更新。");
            ok = true;
            detail = $"第 {number} 章记忆已抽取并更新。";
        }
        catch (Exception ex)
        {
            AddLog("error", "记忆抽取失败：" + ex.Message);
            detail = ex.Message;
        }
        finally
        {
            EndTask();
            NotifyTaskDone(ok, "抽取记忆", detail, id, number);
        }
    }

    public async void GenerateOutline()
    {
        if (!EnsureBook() || !TryBegin()) return;
        var id = SelectedBookId.Value;
        bool ok = false;
        string detail = "";
        try
        {
            await Pipeline.GenerateOutlineAsync(id, Instruction.Value.Trim(), stream: OnStreamEvent);
            AddLog("success", "大纲已生成并保存。");
            Instruction.Value = "";
            ok = true;
            detail = "大纲已生成并保存。";
        }
        catch (Exception ex)
        {
            AddLog("error", "大纲生成失败：" + ex.Message);
            detail = ex.Message;
        }
        finally
        {
            EndTask();
            NotifyTaskDone(ok, "生成大纲", detail, id);
        }
    }

    public async void GenerateCharacters()
    {
        if (!EnsureBook() || !TryBegin()) return;
        var id = SelectedBookId.Value;
        bool ok = false;
        string detail = "";
        try
        {
            await Pipeline.GenerateCharactersAsync(id, Instruction.Value.Trim(), stream: OnStreamEvent);
            AddLog("success", "人物设定已生成并保存。");
            Instruction.Value = "";
            ok = true;
            detail = "人物设定已生成并保存。";
        }
        catch (Exception ex)
        {
            AddLog("error", "人物生成失败：" + ex.Message);
            detail = ex.Message;
        }
        finally
        {
            EndTask();
            NotifyTaskDone(ok, "生成人物", detail, id);
        }
    }

    public async void GenerateWorld()
    {
        if (!EnsureBook() || !TryBegin()) return;
        var id = SelectedBookId.Value;
        bool ok = false;
        string detail = "";
        try
        {
            await Pipeline.GenerateWorldAsync(id, Instruction.Value.Trim(), stream: OnStreamEvent);
            AddLog("success", "世界观设定已生成并保存。");
            Instruction.Value = "";
            ok = true;
            detail = "世界观设定已生成并保存。";
        }
        catch (Exception ex)
        {
            AddLog("error", "世界观生成失败：" + ex.Message);
            detail = ex.Message;
        }
        finally
        {
            EndTask();
            NotifyTaskDone(ok, "生成世界观", detail, id);
        }
    }

    // ---- 会话指令 ----

    /// <summary>提交会话输入框中的内容（Enter 或发送按钮）。</summary>
    public void SetCommandInput(string? v) => CommandInput.Value = v ?? string.Empty;

    public void SubmitCommand() => SendCommand(CommandInput.Value);

    public void RunHelp() => SendCommand("/help");

    public void RunChip(string name)
    {
        if (Busy.Value)
        {
            AddLog("warn", "已有任务进行中，请稍候。");
            return;
        }
        SendCommand("/" + name);
    }

    public void PickCommand(string name)
    {
        CommandInput.Value = "";
        SendCommand("/" + name);
    }

    public void SendCommand(string raw)
    {
        var text = (raw ?? "").Trim();
        if (text.Length == 0)
        {
            AddLog("warn", "请输入指令或创作要求，例如 /next 本章推进主角进入都城。");
            return;
        }
        CommandInput.Value = "";
        if (text.StartsWith("/", StringComparison.Ordinal))
        {
            AddUser(text);
            string body = text.Substring(1).Trim();
            if (body.Length == 0)
            {
                AddAssistant(HelpText());
                return;
            }
            int sp = body.IndexOfAny(new[] { ' ', '\t', '\n', '\r' });
            string name = sp < 0 ? body : body.Substring(0, sp);
            string arg = sp < 0 ? "" : body.Substring(sp + 1).Trim();
            ExecuteCommand(name, arg);
            return;
        }
        var history = new List<ChatLine>(Chat.Value);
        AddUser(text);
        RunAgentAsync(text, history);
    }

    // ---- 对话式共创 Agent ----

    public void CancelCommand()
    {
        var cts = _agentCts;
        if (cts is null || cts.IsCancellationRequested) return;
        try { cts.Cancel(); } catch { }
        AddLog("warn", "已请求取消当前生成。");
    }

    public bool CanCancel() => Streaming.Value && _agentCts is not null;

    async void RunAgentAsync(string text, List<ChatLine> history)
    {
        string bookId = SelectedBookId.Value;
        if (string.IsNullOrWhiteSpace(bookId) || !Store.BookExists(bookId))
        {
            AddLog("warn", "请先在「工作台」创建或打开一部作品，再开始对话。");
            return;
        }
        if (!TryBegin()) return;

        var bot = ActiveBot();
        string botName = bot?.Name ?? "共创助手";
        string botDisplay = bot?.DisplayName ?? "共创助手";

        _agentCts?.Dispose();
        _agentCts = new CancellationTokenSource();
        var cts = _agentCts;
        var token = cts.Token;
        PostToUi(() =>
        {
            StreamLabel.Value = botDisplay;
            StreamThinking.Value = "";
            StreamText.Value = "";
            Streaming.Value = true;
            RunStatus.Value = $"{botName}处理中…";
        });

        var callbacks = new ChatAgentCallbacks
        {
            OnText = delta =>
            {
                lock (_streamLock) _streamBuf.Append(delta);
                ScheduleStreamFlush();
            },
            OnThinking = delta =>
            {
                lock (_streamLock) _streamThinkBuf.Append(delta);
                ScheduleStreamFlush();
            },
            OnToolStart = info => PostToUi(() => AddToolLine(info)),
            OnToolEnd = info => PostToUi(() => UpdateToolLine(info)),
        };

        ChatAgentResult res;
        try
        {
            res = await Agent.SendAsync(bookId, text, history, callbacks, token, bot);
        }
        catch (Exception ex)
        {
            res = new ChatAgentResult { Error = ex.Message };
        }

        PostToUi(FlushStream);
        bool ok = res.Ok || res.Canceled;
        if (res.Canceled)
        {
            AddAssistantWithMeta(string.IsNullOrWhiteSpace(res.Text) || res.Text == "（已取消）" ? "（已取消）" : res.Text,
                res.Thinking, res.Usage, res.Tools, bot);
            AddLog("warn", "已取消本次对话生成。");
        }
        else if (res.Ok)
        {
            string finalText = string.IsNullOrWhiteSpace(res.Text) ? "（无返回内容）" : res.Text;
            AddAssistantWithMeta(finalText, res.Thinking, res.Usage, res.Tools, bot);
        }
        else
        {
            AddLog("error", $"{botName} 执行失败：" + res.Error);
        }

        if (ReferenceEquals(_agentCts, cts))
        {
            _agentCts = null;
            cts.Dispose();
        }
        if (ok && !string.IsNullOrWhiteSpace(SelectedBookId.Value) && SelectedBookId.Value == bookId)
        {
            try
            {
                ReloadChapters();
                RefreshOverviews();
                RefreshStyleState();
                RefreshDeconstructionState();
            }
            catch { }
        }
        EndTask();
        NotifyTaskDone(ok, $"对话助手 · {botName}", res.Canceled ? "已取消" : (ok ? "已完成本轮对话" : res.Error), bookId);
    }

    void AddAssistantWithMeta(string text, string? thinking, LlmUsage? usage, List<ToolCallInfo>? tools, BotDefinition? bot = null)
    {
        var line = new ChatLine(_chatSeq++, "assistant", "", text, NowTime());
        if (!string.IsNullOrWhiteSpace(thinking)) line.Thinking = thinking.Trim();
        if (usage is not null && usage.TotalTokens > 0) line.UsageText = usage.ShortText();
        if (bot is not null)
        {
            line.BotId = bot.Id;
            line.BotName = bot.Name;
            line.BotEmoji = bot.Emoji;
        }
        AppendChat(line);
    }

    void AddToolLine(ToolCallInfo info)
    {
        var line = new ChatLine(_chatSeq++, "tool", "tool", "", NowTime())
        {
            ToolCalls = new List<ToolCallInfo> { CloneTool(info) },
        };
        AppendChat(line);
    }

    void UpdateToolLine(ToolCallInfo info)
    {
        Chat.Update(list =>
        {
            var next = new List<ChatLine>(list);
            for (int i = next.Count - 1; i >= 0; i--)
            {
                var line = next[i];
                if (!line.IsTool || line.ToolCalls is null) continue;
                var target = line.ToolCalls.Find(t => t.Id == info.Id && (string.IsNullOrEmpty(t.Name) || t.Name == info.Name))
                    ?? line.ToolCalls.Find(t => t.Id == info.Id);
                if (target is null) continue;
                target.IsRunning = false;
                target.IsError = info.IsError;
                target.Result = info.Result;
                if (!string.IsNullOrWhiteSpace(info.Arguments) && string.IsNullOrWhiteSpace(target.Arguments))
                    target.Arguments = info.Arguments;
                return next;
            }
            return list;
        });
    }

    static ToolCallInfo CloneTool(ToolCallInfo info) => new()
    {
        Id = info.Id,
        Name = info.Name,
        Arguments = info.Arguments,
        Result = info.Result,
        IsError = info.IsError,
        IsRunning = info.IsRunning,
    };

    void ExecuteCommand(string name, string arg)
    {
        var cmd = StudioCommands.Find(name);
        if (cmd is null)
        {
            AddLog("error", $"未知指令 /{name}，输入 /help 查看全部指令。");
            return;
        }
        if (cmd.NeedsBook && !EnsureBook()) return;
        if (cmd.NeedsChapter && !EnsureChapter()) return;
        switch (cmd.Name)
        {
            case "next":
                Instruction.Value = arg;
                RunFullPipeline();
                break;
            case "draft":
                Instruction.Value = arg;
                WriteChapter();
                break;
            case "audit":
                AuditChapter();
                break;
            case "revise":
                Instruction.Value = arg;
                ReviseChapter();
                break;
            case "memory":
                ExtractMemory();
                break;
            case "save":
                SaveChapterContent();
                break;
            case "approve":
                ApproveChapter();
                break;
            case "outline":
                Instruction.Value = arg;
                GenerateOutline();
                break;
            case "characters":
                Instruction.Value = arg;
                GenerateCharacters();
                break;
            case "world":
                Instruction.Value = arg;
                GenerateWorld();
                break;
            case "open":
                OpenChapterCommand(arg);
                break;
            case "text":
                SwitchTextPane();
                AddLog("info", "中间区域已切换到章节正文。");
                break;
            case "lore":
                SwitchLorePane();
                AddLog("info", "中间区域已切换到资料库。");
                break;
            case "help":
                AddAssistant(HelpText());
                break;
            case "new":
                NewSession();
                break;
            case "sessions":
                ToggleSessions();
                break;
            case "clear":
                NewSession();
                break;
            case "find":
                RunFindCommand(arg);
                break;
            case "versions":
                RunHistoryCommand(arg);
                break;
            case "restore":
                RunRestoreCommand(arg);
                break;
            case "export":
                RunExportCommand(arg);
                break;
            case "filter":
                RunFilterCommand(arg);
                break;
            case "check":
                RunCheckCommand();
                break;
            case "selfcheck":
                RunSelfCheckCommand();
                break;
            case "goal":
                RunGoalCommand(arg);
                break;
            case "stats":
                RunStatsCommand();
                break;
            case "growth":
                RunGrowthCommand(arg);
                break;
            case "bot":
                RunBotsCommand(arg);
                break;
        }
    }

    void OpenChapterCommand(string arg)
    {
        if (!int.TryParse(arg.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) || number <= 0)
        {
            AddLog("warn", "用法：/open <章号>，例如 /open 3。");
            return;
        }
        if (!LoadChapterIntoEditor(number))
        {
            AddLog("warn", $"第 {number} 章不存在。");
            return;
        }
        ActiveTab.Value = "workspace";
        WorkspacePane.Value = "text";
        AddLog("info", $"已打开第 {number} 章。");
    }

    public string HelpText()
    {
        var sb = new StringBuilder();
        sb.Append("可用会话指令：\n");
        foreach (var c in StudioCommands.All)
            sb.Append(c.Usage).Append(" · ").Append(c.Description).Append('\n');
        sb.Append("也可以直接用自然语言对话：当前 Bot 会理解你的意图并自动调用工具（写章节、审校、修订、生成设定、搜索、检查一致性、导出等）。每部作品可拥有多个 Bot，用 /bot 打开管理面板或按名称切换，例如 /bot 主笔。例如：帮我检查设定一致性；审校第 3 章；写下一章，让主角进入都城并埋下一处伏笔。");
        return sb.ToString();
    }

    // ---- 中间区域切换 ----

    public void SwitchTextPane()
    {
        if (!CommitLoreEditIfDirty()) return;
        WorkspacePane.Value = "text";
    }

    public void SwitchLorePane() => WorkspacePane.Value = "lore";

    public void SwitchLoreDocs() => LoreTab.Value = "docs";

    public void SwitchLoreMemory()
    {
        if (!CommitLoreEditIfDirty()) return;
        LoreTab.Value = "memory";
    }

    public void SelectLoreDoc(int index)
    {
        int target = Math.Clamp(index, 0, LoreDocTabs().Count - 1);
        if (target == LoreDocIndex.Value) return;
        bool editing = LoreEditing.Value;
        if (editing && !CommitLoreEditIfDirty()) return;
        if (!editing) ClearLoreEditNotice();
        LoreDocIndex.Value = target;
    }
    // ---- 多模型 API 设置 ----

    public void RefreshProfiles()
    {
        Profiles.Value = new List<LlmConfig>(ConfigStore.Config.Profiles);
        ActiveProfileId.Value = ConfigStore.Config.ActiveProfileId;
    }

    public void ActivateProfile(string id)
    {
        var profile = ConfigStore.ActivateProfile(id);
        RefreshProfiles();
        AddLog("success", $"已启用模型配置「{profile.Name}」。");
    }

    public void BeginNewProfile()
    {
        EditingProfileId.Value = "";
        var preset = LlmPresets.Find("deepseek");
        LoadEditor(new LlmConfig
        {
            Provider = preset?.Provider ?? LlmProvider.OpenAiCompatible,
            BaseUrl = preset?.BaseUrl ?? "https://api.openai.com/v1",
            Model = preset?.DefaultModel ?? "gpt-4o-mini",
            Name = preset?.DefaultName ?? "新配置",
        });
        TestResult.Value = "";
        EditorOpen.Value = true;
    }

    public void BeginEditProfile(string id)
    {
        var profile = ConfigStore.Config.Profiles.FirstOrDefault(p => p.Id == id);
        if (profile is null) return;
        EditingProfileId.Value = profile.Id;
        LoadEditor(profile);
        TestResult.Value = "";
        EditorOpen.Value = true;
    }

    public void CancelEditProfile()
    {
        EditorOpen.Value = false;
        EditingProfileId.Value = "";
        TestResult.Value = "";
    }

    public void ApplyPreset(string key)
    {
        var preset = LlmPresets.Find(key);
        if (preset is null) return;
        EditName.Value = preset.DefaultName;
        EditProvider.Value = preset.Provider.ToString();
        EditBaseUrl.Value = preset.BaseUrl;
        EditModel.Value = preset.DefaultModel;
        EditTemperature.Value = "0.8";
        if (preset.Provider == LlmProvider.Mock) EditApiKey.Value = "";
        string catalogId = ModelCatalog.FindProvider(key) is not null ? key
            : (preset.Key == "kimi" ? "moonshot-ai-cn" : preset.Key == "qwen" ? "qwen-token-plan-cn" : "");
        if (preset.Provider == LlmProvider.Mock) catalogId = "";
        EditCatalogProvider.Value = catalogId;
        EditContextWindow.Value = "";
        EditReasoning.Value = false;
        EditReasoningEffort.Value = "medium";
        EditMaxRetries.Value = "2";
        EditCacheRetention.Value = "";
        TestResult.Value = "";
    }

    public void SaveProfile()
    {
        var cfg = BuildProfileFromEditor();
        if (cfg.Provider != LlmProvider.Mock && cfg.BaseUrl.Length == 0)
        {
            AddLog("warn", "请填写 Base URL。");
            return;
        }
        if (cfg.Provider != LlmProvider.Mock && cfg.Model.Length == 0)
        {
            AddLog("warn", "请填写模型名称。");
            return;
        }
        if (cfg.Name.Length == 0) cfg.Name = LlmPresets.GuessName(cfg);

        var list = ConfigStore.Config.Profiles;
        var existing = string.IsNullOrWhiteSpace(cfg.Id) ? null : list.FirstOrDefault(p => p.Id == cfg.Id);
        bool isNew = existing is null;
        if (existing is null)
        {
            cfg.Id = JsonUtil.NewId("llm");
            list.Add(cfg);
            ConfigStore.Config.ActiveProfileId = cfg.Id;
        }
        else
        {
            existing.Name = cfg.Name;
            existing.Provider = cfg.Provider;
            existing.BaseUrl = cfg.BaseUrl;
            existing.ApiKey = cfg.ApiKey;
            existing.Model = cfg.Model;
            existing.Temperature = cfg.Temperature;
            existing.MaxTokens = cfg.MaxTokens;
            existing.CatalogProvider = cfg.CatalogProvider;
            existing.ContextWindow = cfg.ContextWindow;
            existing.EnableReasoning = cfg.EnableReasoning;
            existing.ReasoningEffort = cfg.ReasoningEffort;
            existing.MaxRetries = cfg.MaxRetries;
            existing.CacheRetention = cfg.CacheRetention;
        }

        ConfigStore.Config.Normalize();
        ConfigStore.Save();
        EditorOpen.Value = false;
        EditingProfileId.Value = "";
        TestResult.Value = "";
        RefreshProfiles();
        AddLog("success", isNew ? $"已添加模型配置「{cfg.Name}」并启用。" : $"模型配置「{cfg.Name}」已保存。");
    }

    public void DeleteProfile(string id)
    {
        var list = ConfigStore.Config.Profiles;
        if (list.Count <= 1)
        {
            AddLog("warn", "至少需要保留一个模型配置。");
            return;
        }
        var profile = list.FirstOrDefault(p => p.Id == id);
        if (profile is null) return;
        list.Remove(profile);
        if (ConfigStore.Config.ActiveProfileId == id)
            ConfigStore.Config.ActiveProfileId = list[0].Id;
        ConfigStore.Config.Normalize();
        ConfigStore.Save();
        if (EditingProfileId.Value == id)
        {
            EditorOpen.Value = false;
            EditingProfileId.Value = "";
        }
        RefreshProfiles();
        AddLog("info", $"已删除模型配置「{profile.Name}」。");
    }

    public async void TestProfile()
    {
        if (Testing.Value) return;
        var cfg = BuildProfileFromEditor();
        if (cfg.Provider != LlmProvider.Mock && cfg.BaseUrl.Length == 0)
        {
            TestResult.Value = "请先填写 Base URL。";
            return;
        }
        Testing.Value = true;
        TestResult.Value = "正在测试连接…";
        try
        {
            string reply = await Llm.TestProfileAsync(cfg);
            if (cfg.IsMock)
            {
                TestResult.Value = "Mock 离线模式：无需网络即可使用。";
            }
            else
            {
                string snippet = reply.Length > 60 ? reply.Substring(0, 60) + "…" : reply;
                TestResult.Value = "连接成功：" + (string.IsNullOrWhiteSpace(snippet) ? "OK" : snippet);
            }
        }
        catch (Exception ex)
        {
            TestResult.Value = "连接失败：" + ex.Message;
        }
        finally
        {
            Testing.Value = false;
        }
    }

    public void ReloadProfiles()
    {
        ConfigStore.Load();
        Dark.Value = ConfigStore.Config.Theme == "dark";
        ApplyTheme();
        RefreshProfiles();
        if (EditorOpen.Value && EditingProfileId.Value.Length > 0)
        {
            var profile = ConfigStore.Config.Profiles.FirstOrDefault(p => p.Id == EditingProfileId.Value);
            if (profile is not null) LoadEditor(profile);
        }
        AddLog("info", "已重新载入模型配置。");
    }

    void LoadEditor(LlmConfig cfg)
    {
        EditName.Value = cfg.Name;
        EditProvider.Value = cfg.Provider.ToString();
        EditBaseUrl.Value = cfg.BaseUrl;
        EditApiKey.Value = cfg.ApiKey;
        EditModel.Value = cfg.Model;
        EditTemperature.Value = cfg.Temperature.ToString("0.##", CultureInfo.InvariantCulture);
        EditMaxTokens.Value = cfg.MaxTokens.ToString(CultureInfo.InvariantCulture);
        EditCatalogProvider.Value = cfg.CatalogProvider ?? "";
        EditContextWindow.Value = cfg.ContextWindow > 0 ? cfg.ContextWindow.ToString(CultureInfo.InvariantCulture) : "";
        EditReasoning.Value = cfg.EnableReasoning;
        EditReasoningEffort.Value = string.IsNullOrWhiteSpace(cfg.ReasoningEffort) ? "medium" : cfg.ReasoningEffort;
        EditMaxRetries.Value = Math.Max(0, cfg.MaxRetries).ToString(CultureInfo.InvariantCulture);
        EditCacheRetention.Value = cfg.CacheRetention ?? "";
    }

    public IReadOnlyList<CatalogProviderInfo> CatalogProviders() => ModelCatalog.Providers;

    public IReadOnlyList<CatalogModelInfo> CatalogModels()
    {
        var provider = ModelCatalog.FindProvider(EditCatalogProvider.Value);
        return provider?.Models ?? Array.Empty<CatalogModelInfo>();
    }

    public void ApplyCatalogProvider(string? providerId)
    {
        string id = providerId ?? "";
        EditCatalogProvider.Value = id;
        var provider = ModelCatalog.FindProvider(id);
        if (provider is null) return;
        EditProvider.Value = string.Equals(id, "anthropic", StringComparison.OrdinalIgnoreCase) ? "Anthropic" : "OpenAiCompatible";
        EditBaseUrl.Value = provider.BaseUrl;
        var first = provider.Models.FirstOrDefault();
        if (first is not null) ApplyCatalogModel(first.Id);
    }

    public void ApplyCatalogModel(string? modelId)
    {
        string id = modelId ?? "";
        var model = CatalogModels().FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
        if (model is null) return;
        EditModel.Value = model.Id;
        if (model.ContextWindow > 0)
            EditContextWindow.Value = model.ContextWindow.ToString(CultureInfo.InvariantCulture);
        EditReasoning.Value = model.Reasoning;
        if (string.IsNullOrWhiteSpace(EditName.Value) || EditName.Value == "新配置")
            EditName.Value = model.Name;
    }

    public string CatalogModelHint()
    {
        var model = CatalogModels().FirstOrDefault(m => string.Equals(m.Id, EditModel.Value.Trim(), StringComparison.OrdinalIgnoreCase));
        if (model is null) return "未在内置目录中找到该模型，将按自定义模型处理。";
        var sb = new StringBuilder();
        sb.Append($"上下文 {model.ContextWindow:N0} · 最大输出 {model.MaxTokens:N0}");
        if (model.Reasoning) sb.Append(" · 支持思考");
        if (model.InputCost > 0 || model.OutputCost > 0)
            sb.Append($" · ${model.InputCost:0.###}/${model.OutputCost:0.###} 每百万 tokens");
        return sb.ToString();
    }

    LlmConfig BuildProfileFromEditor()
    {
        var cfg = new LlmConfig
        {
            Id = EditingProfileId.Value,
            Name = EditName.Value.Trim(),
            BaseUrl = EditBaseUrl.Value.Trim(),
            ApiKey = EditApiKey.Value.Trim(),
            Model = EditModel.Value.Trim(),
        };
        if (Enum.TryParse<LlmProvider>(EditProvider.Value, out var provider)) cfg.Provider = provider;
        if (double.TryParse(EditTemperature.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var temp))
            cfg.Temperature = Math.Clamp(temp, 0, 2);
        if (int.TryParse(EditMaxTokens.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var max) && max > 0)
            cfg.MaxTokens = max;
        cfg.CatalogProvider = EditCatalogProvider.Value.Trim();
        if (int.TryParse(EditContextWindow.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var window) && window > 0)
            cfg.ContextWindow = window;
        cfg.EnableReasoning = EditReasoning.Value;
        cfg.ReasoningEffort = string.IsNullOrWhiteSpace(EditReasoningEffort.Value) ? "medium" : EditReasoningEffort.Value.Trim().ToLowerInvariant();
        if (int.TryParse(EditMaxRetries.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var retries))
            cfg.MaxRetries = Math.Clamp(retries, 0, 10);
        cfg.CacheRetention = EditCacheRetention.Value.Trim();
        return cfg;
    }

    // ---- 任务助手 ----

    bool EnsureBook()
    {
        if (string.IsNullOrWhiteSpace(SelectedBookId.Value))
        {
            AddLog("warn", "请先选择或新建作品。");
            return false;
        }
        return true;
    }

    bool EnsureChapter()
    {
        if (SelectedChapterNumber.Value <= 0)
        {
            AddLog("warn", "请先选择章节。");
            return false;
        }
        return true;
    }

    bool TryBegin()
    {
        if (Busy.Value)
        {
            AddLog("warn", "已有任务进行中，请稍候。");
            return false;
        }
        Busy.Value = true;
        Percent.Value = 0;
        StepIndex.Value = -1;
        ResetStream();
        RefreshTrayTooltip();
        return true;
    }

    void EndTask()
    {
        Busy.Value = false;
        Percent.Value = 100;
        StepIndex.Value = _pipelineSteps.Length;
        RunStatus.Value = "就绪";
        RefreshTrayTooltip();
        RefreshSessions();
        PostToUi(() =>
        {
            FlushStream();
            Streaming.Value = false;
        });
    }

    // ---- 流式输出 ----

    void ResetStream()
    {
        lock (_streamLock)
        {
            _streamBuf.Clear();
            _streamThinkBuf.Clear();
            _streamFlushQueued = false;
        }
        StreamText.Value = "";
        StreamThinking.Value = "";
        StreamLabel.Value = "";
        Streaming.Value = false;
    }

    /// <summary>流水线回调（可能在后台线程）：把增量文本合并后节流刷新到界面。</summary>
    void OnStreamEvent(StreamEvent ev)
    {
        switch (ev.Kind)
        {
            case StreamEventKind.Begin:
                lock (_streamLock)
                {
                    _streamBuf.Clear();
                    _streamThinkBuf.Clear();
                    _streamFlushQueued = false;
                }
                PostToUi(() =>
                {
                    StreamLabel.Value = ev.Label;
                    StreamText.Value = "";
                    StreamThinking.Value = "";
                    Streaming.Value = true;
                });
                break;

            case StreamEventKind.Delta:
                lock (_streamLock) _streamBuf.Append(ev.Text);
                ScheduleStreamFlush();
                break;

            case StreamEventKind.Thinking:
                lock (_streamLock) _streamThinkBuf.Append(ev.Text);
                ScheduleStreamFlush();
                break;

            case StreamEventKind.End:
                PostToUi(() =>
                {
                    FlushStream();
                    Streaming.Value = false;
                });
                break;
        }
    }

    void ScheduleStreamFlush()
    {
        lock (_streamLock)
        {
            if (_streamFlushQueued) return;
            _streamFlushQueued = true;
        }
        long since = Environment.TickCount64 - _lastStreamFlushMs;
        if (since >= 40)
        {
            PostToUi(FlushStream);
        }
        else
        {
            _ = Task.Delay((int)(40 - since)).ContinueWith(_ => PostToUi(FlushStream));
        }
    }

    void FlushStream()
    {
        string text;
        string thinking;
        lock (_streamLock)
        {
            _streamFlushQueued = false;
            text = _streamBuf.ToString();
            thinking = _streamThinkBuf.ToString();
        }
        _lastStreamFlushMs = Environment.TickCount64;
        if (!string.Equals(StreamText.Value, text, StringComparison.Ordinal))
            StreamText.Value = text;
        if (!string.Equals(StreamThinking.Value, thinking, StringComparison.Ordinal))
            StreamThinking.Value = thinking;
    }

    void PostToUi(Action action)
    {
        var dispatcher = _dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.Post(action);
            return;
        }
        action();
    }

    IProgress<PipelineProgress> MakeProgress() => new Progress<PipelineProgress>(p =>
    {
        Percent.Value = p.Percent;
        RunStatus.Value = p.Message;
        int idx = StepIndexOf(p.Stage);
        if (p.Stage is PipelineStage.Done or PipelineStage.Failed) idx = _pipelineSteps.Length;
        if (idx > StepIndex.Value) StepIndex.Value = idx;
        string detail = string.IsNullOrWhiteSpace(p.Detail) ? "" : " · " + p.Detail;
        AddLog("stage", p.Message + detail);
    });

    // ---- 会话消息 ----

    public void AddLog(string kind, string text) => AppendChat(new ChatLine(_chatSeq++, "log", kind, text, NowTime()));

    void AddUser(string text) => AppendChat(new ChatLine(_chatSeq++, "user", "", text, NowTime()));

    void AddAssistant(string text) => AppendChat(new ChatLine(_chatSeq++, "assistant", "", text, NowTime()));

    void ResetChat()
    {
        _session = null;
        _sessionDirty = false;
        CurrentSessionId.Value = "";
        Chat.Value = new List<ChatLine>();
        _chatSeq = 0;
    }

    void AppendChat(ChatLine message)
    {
        Chat.Update(list =>
        {
            var next = new List<ChatLine>(list.Count + 1);
            next.AddRange(list);
            next.Add(message);
            const int Max = 300;
            if (next.Count > Max) next.RemoveRange(0, next.Count - Max);
            return next;
        });
        if (_session is not null && !_suppressSessionSave)
        {
            _sessionDirty = true;
            SaveCurrentSession();
        }
    }

    static string NowTime() => DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    // ---- 会话历史 ----

    public void RefreshSessions()
    {
        SessionList.Value = Sessions.List();
    }


    public void ToggleSessions()
    {
        if (ShowSessions.Value)
        {
            ShowSessions.Value = false;
            return;
        }
        SaveCurrentSession();
        RefreshSessions();
        ShowSessions.Value = true;
    }

    public void CloseSessions() => ShowSessions.Value = false;

    public void NewSession()
    {
        SaveCurrentSession();
        StartSession(SelectedBookId.Value, CurrentBookTitle(), isNew: true);
        ShowSessions.Value = false;
        RefreshSessions();
    }

    public void SwitchSession(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        if (id == CurrentSessionId.Value)
        {
            ShowSessions.Value = false;
            return;
        }
        var target = Sessions.Load(id);
        if (target is null)
        {
            RefreshSessions();
            return;
        }
        SaveCurrentSession();
        if (target.BookId != SelectedBookId.Value
            && !string.IsNullOrWhiteSpace(target.BookId)
            && Store.BookExists(target.BookId))
        {
            OpenBookCore(target.BookId, loadSession: false);
        }
        RestoreSession(target);
        GoWorkspace();
        ShowSessions.Value = false;
        RefreshSessions();
    }

    public void DeleteSession(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        Sessions.Delete(id);
        if (id == CurrentSessionId.Value)
        {
            _session = null;
            _sessionDirty = false;
            CurrentSessionId.Value = "";
            RestoreLatestSessionForBook(SelectedBookId.Value, CurrentBookTitle());
        }
        RefreshSessions();
        try { Toasts.Info("已删除会话", "该会话记录已从历史中移除。"); } catch { }
    }

    void SaveCurrentSession()
    {
        var session = _session;
        if (session is null || !_sessionDirty) return;
        var messages = new List<ChatLine>(Chat.Value);
        if (messages.Count == 0) return;
        session.Messages = messages;
        session.UpdatedAt = JsonUtil.Now();
        session.BotId = ActiveBotId.Value;
        session.BotName = ActiveBotName();
        if (string.IsNullOrWhiteSpace(session.Title)) session.Title = DeriveSessionTitle(messages);
        if (!string.IsNullOrWhiteSpace(SelectedBookId.Value) && session.BookId == SelectedBookId.Value)
            session.BookTitle = CurrentBookTitle();
        Sessions.Save(session);
        bool isNewSession = !SessionList.Value.Exists(s => s.Id == session.Id);
        if (ShowSessions.Value || isNewSession) RefreshSessions();
    }

    static string DeriveSessionTitle(List<ChatLine> messages)
    {
        var first = messages.FirstOrDefault(m => m.IsUser) ?? messages.FirstOrDefault(m => m.IsAssistant);
        string text = (first?.Text ?? "新会话").Replace("\r", " ").Replace("\n", " ").Trim();
        if (text.Length > 22) text = text.Substring(0, 22) + "…";
        return text.Length == 0 ? "新会话" : text;
    }

    void StartSession(string bookId, string bookTitle, bool isNew = false)
    {
        var session = new ChatSessionRecord
        {
            Id = JsonUtil.NewId("sess"),
            BookId = bookId ?? "",
            BookTitle = bookTitle ?? "",
            BotId = ActiveBotId.Value,
            BotName = ActiveBotName(),
            CreatedAt = JsonUtil.Now(),
            UpdatedAt = JsonUtil.Now(),
        };
        _session = session;
        _sessionDirty = false;
        CurrentSessionId.Value = session.Id;
        Chat.Value = new List<ChatLine>();
        _chatSeq = 0;

        _suppressSessionSave = true;
        bool hasBook = !string.IsNullOrWhiteSpace(session.BookId);
        if (isNew)
            AddLog("info", hasBook ? $"已开始新会话 · 《{session.BookTitle}》" : "已开始新会话。");
        else if (hasBook)
            AddLog("info", $"已打开《{session.BookTitle}》");
        AddAssistant(hasBook
            ? $"直接输入创作要求即可与「{ActiveBotDisplay()}」对话（会自动调用工具完成写作、审校、设定与查询）；输入 /bot 管理或切换本书 Bot，输入 / 或 /help 查看全部会话指令。"
            : "请先在「工作台」创建或打开一部作品；输入 / 或 /help 查看全部会话指令。");
        _suppressSessionSave = false;
    }

    void RestoreSession(ChatSessionRecord session)
    {
        _session = session;
        _sessionDirty = true;
        CurrentSessionId.Value = session.Id;
        ApplySessionBot(session);
        var messages = session.Messages is null ? new List<ChatLine>() : new List<ChatLine>(session.Messages);
        Chat.Value = messages;
        _chatSeq = messages.Count == 0 ? 0 : messages.Max(m => m.Id) + 1;
    }

    void RestoreLatestSessionForBook(string bookId, string bookTitle)
    {
        string key = bookId ?? "";
        var latest = Sessions.List().FirstOrDefault(s => string.Equals(s.BookId ?? "", key, StringComparison.Ordinal));
        if (latest is not null) RestoreSession(latest);
        else StartSession(key, bookTitle);
    }
}

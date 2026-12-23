using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AwAUI.UI;
using NovelAgent.Models;
using NovelAgent.Services;

namespace NovelAgent.Components;

/// <summary>多 Bot：每本书可创建多个拥有独立人设、定位与模型配置的 Bot，并在对话中随时切换。</summary>
public sealed partial class StudioState
{
    static readonly string[] BotEmojiPool = { "🤖", "🧭", "🎭", "🌙", "⚔️", "📚", "🖋️", "🧩" };

    public State<List<BotDefinition>> BotList { get; private set; } = null!;
    public State<string> ActiveBotId { get; private set; } = null!;
    public State<bool> ShowBots { get; private set; } = null!;
    public State<bool> BotEditorOpen { get; private set; } = null!;
    public State<string> EditingBotId { get; private set; } = null!;
    public State<string> BotNameInput { get; private set; } = null!;
    public State<string> BotEmojiInput { get; private set; } = null!;
    public State<string> BotRoleInput { get; private set; } = null!;
    public State<string> BotPersonaInput { get; private set; } = null!;
    public State<string> BotModelProfileId { get; private set; } = null!;

    void InitBotStates()
    {
        BotList = new State<List<BotDefinition>>(new List<BotDefinition>());
        ActiveBotId = new State<string>("");
        ShowBots = new State<bool>(false);
        BotEditorOpen = new State<bool>(false);
        EditingBotId = new State<string>("");
        BotNameInput = new State<string>("");
        BotEmojiInput = new State<string>("🤖");
        BotRoleInput = new State<string>("");
        BotPersonaInput = new State<string>("");
        BotModelProfileId = new State<string>("");
    }

    /// <summary>把当前作品的 Bot 列表与选中项同步到响应式状态（打开作品、增删改 Bot 后调用）。</summary>
    public void RefreshBots()
    {
        var book = CurrentBook();
        var bots = book?.Bots ?? new List<BotDefinition>();
        BotList.Value = new List<BotDefinition>(bots);
        string active = book?.ActiveBotId ?? "";
        if (string.IsNullOrWhiteSpace(active) || !bots.Exists(b => b.Id == active))
            active = bots.Count > 0 ? bots[0].Id : "";
        ActiveBotId.Value = active;
    }

    public List<BotDefinition> BookBots()
    {
        var book = CurrentBook();
        if (book is null) return new List<BotDefinition>();
        BotCatalog.Normalize(book);
        return book.Bots;
    }

    public int BotCount() => BotList.Value.Count;

    public bool HasBots() => BotList.Value.Count > 0;

    public string BotCountText()
    {
        int n = BotList.Value.Count;
        if (n == 0) return "当前作品还没有 Bot";
        return $"共 {n} 个 Bot · 当前：{ActiveBotDisplay()}";
    }

    public string BotToggleClass() => ShowBots.Value ? "cmd-chip is-active" : "cmd-chip";

    public string BotToggleText() => ShowBots.Value ? "收起 Bot" : $"Bot {BotCount()}";

    public string BotBarToggleText() => ShowBots.Value ? "收起" : "管理";

    public string BotChipLabel(BotDefinition b) => b?.DisplayName ?? "";

    public string BotItemMeta(BotDefinition b) => b is null ? "" : $"{b.Role} · {BotModelText(b)}";

    public string BotProfileOptionLabel(LlmConfig p) => p is null ? "" : $"{p.Name} · {ProfileModelText(p)}";

    public BotDefinition? ActiveBot()
    {
        var bots = BotList.Value;
        string id = ActiveBotId.Value;
        for (int i = 0; i < bots.Count; i++)
            if (string.Equals(bots[i].Id, id, StringComparison.Ordinal)) return bots[i];
        return bots.Count > 0 ? bots[0] : null;
    }

    public bool IsActiveBot(string id) => string.Equals(id, ActiveBotId.Value, StringComparison.Ordinal);

    public string ActiveBotName() => ActiveBot()?.Name ?? "共创助手";

    public string ActiveBotDisplay()
    {
        var bot = ActiveBot();
        if (bot is null) return "共创助手";
        return string.IsNullOrWhiteSpace(bot.Emoji) ? bot.Name : bot.Emoji + " " + bot.Name;
    }

    public string ActiveBotRole() => ActiveBot()?.Role ?? "";

    public string ActiveBotModelText() => ActiveBot() is { } bot ? BotModelText(bot) : "跟随当前模型";

    public string BotChipClass(BotDefinition b) => IsActiveBot(b.Id) ? "bot-chip is-active" : "bot-chip";

    public string BotItemClass(BotDefinition b) => IsActiveBot(b.Id) ? "bot-item is-active" : "bot-item";

    public string BotModelText(BotDefinition b)
    {
        if (b is null || string.IsNullOrWhiteSpace(b.ModelProfileId)) return "跟随当前模型";
        var profiles = Profiles.Value;
        for (int i = 0; i < profiles.Count; i++)
            if (string.Equals(profiles[i].Id, b.ModelProfileId, StringComparison.Ordinal))
                return profiles[i].Name;
        return "跟随当前模型";
    }

    public string BotPersonaPreview(BotDefinition b)
    {
        var t = (b?.Persona ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        if (t.Length == 0) return "尚未填写人设指令";
        return t.Length > 56 ? t.Substring(0, 56) + "…" : t;
    }

    public string BotEditorTitle() => string.IsNullOrWhiteSpace(EditingBotId.Value) ? "新建 Bot" : "编辑 Bot";

    public string BotEditorSaveText() => string.IsNullOrWhiteSpace(EditingBotId.Value) ? "创建 Bot" : "保存修改";

    public void ApplyBotModelProfile(string? value) => BotModelProfileId.Value = value ?? "";

    // ---- 面板与增删改查 ----

    public void ToggleBots()
    {
        if (ShowBots.Value)
        {
            ShowBots.Value = false;
            return;
        }
        if (!RequireBook()) return;
        ShowSessions.Value = false;
        ShowBots.Value = true;
    }

    public void CloseBots() => ShowBots.Value = false;

    public void SelectBot(string id)
    {
        var book = CurrentBook();
        if (book is null || string.IsNullOrWhiteSpace(id)) return;
        BotCatalog.Normalize(book);
        var bot = book.Bots.Find(b => b.Id == id);
        if (bot is null) return;
        if (Busy.Value)
        {
            AddLog("warn", "当前有任务正在进行，完成后再切换 Bot。");
            return;
        }
        if (string.Equals(book.ActiveBotId, id, StringComparison.Ordinal) && ActiveBotId.Value == id)
        {
            RefreshBots();
            return;
        }
        book.ActiveBotId = id;
        Store.SaveBook(book);
        RefreshBots();
        SyncSessionBot();
        AddLog("info", $"已切换到 Bot「{bot.DisplayName}」（{bot.Role}）。");
    }

    public void NewBot()
    {
        var book = CurrentBook();
        if (book is null) return;
        BotCatalog.Normalize(book);
        if (Busy.Value)
        {
            AddLog("warn", "当前有任务正在进行，完成后再编辑 Bot。");
            return;
        }
        if (book.Bots.Count >= BotCatalog.MaxBotsPerBook)
        {
            AddLog("warn", $"每部作品最多创建 {BotCatalog.MaxBotsPerBook} 个 Bot。");
            return;
        }
        ShowSessions.Value = false;
        ShowBots.Value = true;
        EditingBotId.Value = "";
        BotNameInput.Value = "";
        BotEmojiInput.Value = NextBotEmoji(book.Bots);
        BotRoleInput.Value = "";
        BotPersonaInput.Value = "";
        BotModelProfileId.Value = "";
        BotEditorOpen.Value = true;
    }

    static string NextBotEmoji(List<BotDefinition> bots)
    {
        for (int i = 0; i < BotEmojiPool.Length; i++)
        {
            string candidate = BotEmojiPool[(bots.Count + i) % BotEmojiPool.Length];
            if (!bots.Exists(b => string.Equals(b.Emoji, candidate, StringComparison.Ordinal))) return candidate;
        }
        return BotEmojiPool[bots.Count % BotEmojiPool.Length];
    }

    public void EditBot(string id)
    {
        var book = CurrentBook();
        if (book is null) return;
        BotCatalog.Normalize(book);
        var bot = book.Bots.Find(b => b.Id == id);
        if (bot is null) return;
        if (Busy.Value)
        {
            AddLog("warn", "当前有任务正在进行，完成后再编辑 Bot。");
            return;
        }
        ShowSessions.Value = false;
        ShowBots.Value = true;
        EditingBotId.Value = bot.Id;
        BotNameInput.Value = bot.Name;
        BotEmojiInput.Value = bot.Emoji;
        BotRoleInput.Value = bot.Role;
        BotPersonaInput.Value = bot.Persona;
        BotModelProfileId.Value = bot.ModelProfileId;
        BotEditorOpen.Value = true;
    }

    public void CancelBotEditor()
    {
        BotEditorOpen.Value = false;
        EditingBotId.Value = "";
    }

    public void SaveBot()
    {
        var book = CurrentBook();
        if (book is null) return;
        if (Busy.Value)
        {
            AddLog("warn", "当前有任务正在进行，完成后再保存 Bot。");
            return;
        }
        BotCatalog.Normalize(book);

        string name = NormalizeBotText(BotNameInput.Value, 24);
        if (name.Length == 0)
        {
            AddLog("warn", "请先填写 Bot 名称。");
            return;
        }
        string emoji = NormalizeBotText(BotEmojiInput.Value, 8);
        if (emoji.Length == 0) emoji = "🤖";
        string role = NormalizeBotText(BotRoleInput.Value, 32);
        if (role.Length == 0) role = "自定义 Bot";
        string persona = (BotPersonaInput.Value ?? "").Trim();
        if (persona.Length > 2000) persona = persona.Substring(0, 2000);
        string profileId = (BotModelProfileId.Value ?? "").Trim();
        if (profileId.Length > 0 && !ConfigStore.Config.Profiles.Exists(p => p.Id == profileId)) profileId = "";
        string now = JsonUtil.Now();

        string editing = EditingBotId.Value;
        if (string.IsNullOrWhiteSpace(editing))
        {
            if (book.Bots.Count >= BotCatalog.MaxBotsPerBook)
            {
                AddLog("warn", $"每部作品最多创建 {BotCatalog.MaxBotsPerBook} 个 Bot。");
                return;
            }
            var bot = new BotDefinition
            {
                Id = JsonUtil.NewId("bot"),
                Name = name,
                Emoji = emoji,
                Role = role,
                Persona = persona,
                ModelProfileId = profileId,
                Builtin = false,
                CreatedAt = now,
                UpdatedAt = now,
            };
            book.Bots.Add(bot);
            book.ActiveBotId = bot.Id;
            Store.SaveBook(book);
            BotEditorOpen.Value = false;
            EditingBotId.Value = "";
            RefreshBots();
            SyncSessionBot();
            AddLog("success", $"已创建并切换到 Bot「{bot.DisplayName}」（{bot.Role}）。");
            return;
        }

        var target = book.Bots.Find(b => b.Id == editing);
        if (target is null)
        {
            BotEditorOpen.Value = false;
            EditingBotId.Value = "";
            RefreshBots();
            AddLog("warn", "要编辑的 Bot 已不存在。");
            return;
        }
        target.Name = name;
        target.Emoji = emoji;
        target.Role = role;
        target.Persona = persona;
        target.ModelProfileId = profileId;
        target.UpdatedAt = now;
        Store.SaveBook(book);
        BotEditorOpen.Value = false;
        EditingBotId.Value = "";
        RefreshBots();
        SyncSessionBot();
        AddLog("success", $"已保存 Bot「{target.DisplayName}」（{target.Role}）。");
    }

    public void DeleteBot(string id)
    {
        var book = CurrentBook();
        if (book is null || string.IsNullOrWhiteSpace(id)) return;
        BotCatalog.Normalize(book);
        if (Busy.Value)
        {
            AddLog("warn", "当前有任务正在进行，完成后再删除 Bot。");
            return;
        }
        var bot = book.Bots.Find(b => b.Id == id);
        if (bot is null) return;
        if (book.Bots.Count <= 1)
        {
            AddLog("warn", "每部作品至少保留一个 Bot。");
            return;
        }
        book.Bots.Remove(bot);
        if (string.Equals(book.ActiveBotId, id, StringComparison.Ordinal))
            book.ActiveBotId = book.Bots[0].Id;
        Store.SaveBook(book);
        if (string.Equals(EditingBotId.Value, id, StringComparison.Ordinal))
        {
            BotEditorOpen.Value = false;
            EditingBotId.Value = "";
        }
        RefreshBots();
        SyncSessionBot();
        AddLog("info", $"已删除 Bot「{bot.DisplayName}」。");
    }

    static string NormalizeBotText(string? raw, int maxLength)
    {
        string text = (raw ?? "").Trim().Replace("\r", " ").Replace("\n", " ");
        if (text.Length > maxLength) text = text.Substring(0, maxLength).Trim();
        return text;
    }

    // ---- 会话与 Bot 联动 ----

    void SyncSessionBot()
    {
        if (_session is null) return;
        _session.BotId = ActiveBotId.Value;
        _session.BotName = ActiveBotName();
        if (_sessionDirty) SaveCurrentSession();
    }

    void ApplySessionBot(ChatSessionRecord session)
    {
        var book = CurrentBook();
        if (book is null || session is null) return;
        BotCatalog.Normalize(book);
        var bookBots = book.Bots ?? new List<BotDefinition>();
        string target = "";
        if (!string.IsNullOrWhiteSpace(session.BotId) && bookBots.Exists(b => b.Id == session.BotId))
            target = session.BotId;
        else if (!string.IsNullOrWhiteSpace(book.ActiveBotId) && bookBots.Exists(b => b.Id == book.ActiveBotId))
            target = book.ActiveBotId;
        else if (bookBots.Count > 0)
            target = bookBots[0].Id;
        ActiveBotId.Value = target;
        if (target.Length > 0 && !string.Equals(book.ActiveBotId, target, StringComparison.Ordinal))
            book.ActiveBotId = target;
        BotList.Value = new List<BotDefinition>(bookBots);
    }

    /// <summary>处理 /bot [名称或序号]：不带参数打开 Bot 管理面板，带参数则切换到对应 Bot。</summary>
    public void RunBotsCommand(string arg)
    {
        if (!RequireBook()) return;
        string q = (arg ?? "").Trim();
        if (q.Length == 0)
        {
            ToggleBots();
            return;
        }
        var bots = BookBots();
        BotDefinition? match = null;
        if (int.TryParse(q, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
        {
            if (index >= 1 && index <= bots.Count) match = bots[index - 1];
        }
        match ??= bots.FirstOrDefault(b => string.Equals(b.Name, q, StringComparison.OrdinalIgnoreCase))
            ?? bots.FirstOrDefault(b => b.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            string names = string.Join("、", bots.Select(b => b.Name));
            AddLog("warn", $"未找到 Bot「{q}」。本书可用 Bot：{names}");
            return;
        }
        SelectBot(match.Id);
        if (IsActiveBot(match.Id) && !Busy.Value)
            AddLog("info", $"当前 Bot：{ActiveBotDisplay()}（{ActiveBotRole()}）· {ActiveBotModelText()}");
    }
}

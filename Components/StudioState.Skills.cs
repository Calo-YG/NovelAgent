using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AwAUI.Shadcn;
using AwAUI.UI;
using NovelAgent.Models;
using NovelAgent.Services;

namespace NovelAgent.Components;

/// <summary>自定义 Skill：在技能页创建、编辑、删除用户 Skill，并自动参与对话技能匹配。</summary>
public sealed partial class StudioState
{
    public State<List<SkillDefinition>> SkillList { get; private set; } = null!;
    public State<bool> SkillEditorOpen { get; private set; } = null!;
    public State<string> EditingSkillName { get; private set; } = null!;
    public State<string> SkillNameInput { get; private set; } = null!;
    public State<string> SkillTitleInput { get; private set; } = null!;
    public State<string> SkillDescriptionInput { get; private set; } = null!;
    public State<string> SkillCategoryInput { get; private set; } = null!;
    public State<string> SkillVersionInput { get; private set; } = null!;
    public State<string> SkillTagsInput { get; private set; } = null!;
    public State<string> SkillAllowedToolsInput { get; private set; } = null!;
    public State<string> SkillBodyInput { get; private set; } = null!;
    public State<string> ConfirmDeleteSkillName { get; private set; } = null!;
    public State<string> ViewingSkillName { get; private set; } = null!;

    void InitSkillStates()
    {
        SkillList = new State<List<SkillDefinition>>(new List<SkillDefinition>());
        ViewingSkillName = new State<string>("");
        SkillEditorOpen = new State<bool>(false);
        EditingSkillName = new State<string>("");
        SkillNameInput = new State<string>("");
        SkillTitleInput = new State<string>("");
        SkillDescriptionInput = new State<string>("");
        SkillCategoryInput = new State<string>("custom");
        SkillVersionInput = new State<string>("1.0.0");
        SkillTagsInput = new State<string>("");
        SkillAllowedToolsInput = new State<string>("");
        SkillBodyInput = new State<string>("");
        ConfirmDeleteSkillName = new State<string>("");
        RefreshSkills();
    }

    public void RefreshSkills()
    {
        SkillList.Value = new List<SkillDefinition>(Skills.Skills);
    }

    public List<SkillDefinition> UserSkillItems() => SkillList.Value.FindAll(s => s.Source == SkillSource.User);

    public List<SkillDefinition> BuiltinSkillItems() => SkillList.Value.FindAll(s => s.Source == SkillSource.BuiltIn);

    public int SkillCount() => SkillList.Value.Count;

    public int UserSkillCount() => UserSkillItems().Count;

    public int BuiltinSkillCount() => BuiltinSkillItems().Count;

    public bool HasUserSkills() => UserSkillCount() > 0;

    public string UserSkillSummaryText() => UserSkillCount() == 0 ? "还没有自定义 Skill" : $"共 {UserSkillCount()} 个自定义 Skill";

    public string BuiltinSkillSummaryText() => $"共 {BuiltinSkillCount()} 个内置技能";

    public bool IsUserSkill(SkillDefinition s) => s is not null && s.Source == SkillSource.User;

    public string SkillSourceText(SkillDefinition s) => s?.Source switch
    {
        SkillSource.User => "自定义",
        SkillSource.Project => "本书",
        _ => "内置",
    };

    public BadgeVariant SkillSourceBadge(SkillDefinition s) =>
        s is not null && s.Source == SkillSource.User ? BadgeVariant.Secondary : BadgeVariant.Outline;

    public string SkillBodyPreview(SkillDefinition s)
    {
        string text = (s?.Body ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        if (text.Length == 0) return "（暂无指令正文）";
        return text.Length > 120 ? text.Substring(0, 120) + "…" : text;
    }

    public string SkillEditorTitle() => string.IsNullOrWhiteSpace(EditingSkillName.Value)
        ? "新建自定义 Skill"
        : $"编辑 Skill · {EditingSkillName.Value}";

    public string SkillEditorSaveText() => string.IsNullOrWhiteSpace(EditingSkillName.Value) ? "创建 Skill" : "保存修改";

    public bool IsConfirmingDeleteSkill(string name) => !string.IsNullOrWhiteSpace(name) && string.Equals(ConfirmDeleteSkillName.Value, name, StringComparison.Ordinal);

    // ---- 查看 Skill 详情 ----

    public SkillDefinition? ViewedSkill()
    {
        string name = ViewingSkillName.Value;
        if (string.IsNullOrWhiteSpace(name)) return null;
        return SkillList.Value.Find(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    public bool HasViewedSkill() => ViewedSkill() is not null;

    public bool IsViewingSkill(string name) => !string.IsNullOrWhiteSpace(name) && string.Equals(ViewingSkillName.Value, name, StringComparison.Ordinal);

    public void ViewSkill(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var skill = SkillList.Value.Find(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (skill is null) return;
        ActiveTab.Value = "skills";
        SkillEditorOpen.Value = false;
        EditingSkillName.Value = "";
        ConfirmDeleteSkillName.Value = "";
        ViewingSkillName.Value = skill.Name;
    }

    public void CloseSkillView() => ViewingSkillName.Value = "";

    public string ViewedSkillTitle() => ViewedSkill()?.Title ?? "";
    public string ViewedSkillName() => ViewedSkill()?.Name ?? "";
    public string ViewedSkillDescription() => ViewedSkill()?.Description ?? "";
    public string ViewedSkillBody() => ViewedSkill()?.Body ?? "";
    public string ViewedSkillPath() => ViewedSkill()?.FilePath ?? "";
    public string ViewedSkillSourceText() => ViewedSkill() is { } s ? SkillSourceText(s) : "";
    public BadgeVariant ViewedSkillSourceBadge() => ViewedSkill() is { } s ? SkillSourceBadge(s) : BadgeVariant.Outline;
    public bool ViewedSkillEditable() => ViewedSkill() is { Source: SkillSource.User };
    public string ViewedSkillMetaText() => ViewedSkill() is { } s ? SkillMetaText(s) : "";
    public string ViewedSkillTagsText() => ViewedSkill() is { } s && s.Tags.Count > 0 ? "标签：" + string.Join("、", s.Tags) : "";
    public string ViewedSkillToolsText() => ViewedSkill() is { } s && !string.IsNullOrWhiteSpace(s.AllowedTools) ? "允许工具：" + s.AllowedTools : "";

    public void EditViewedSkill()
    {
        string name = ViewingSkillName.Value;
        if (string.IsNullOrWhiteSpace(name)) return;
        ViewingSkillName.Value = "";
        EditSkill(name);
    }

    public void NewSkill()
    {
        ActiveTab.Value = "skills";
        ViewingSkillName.Value = "";
        ConfirmDeleteSkillName.Value = "";
        EditingSkillName.Value = "";
        SkillNameInput.Value = "";
        SkillTitleInput.Value = "";
        SkillDescriptionInput.Value = "";
        SkillCategoryInput.Value = "custom";
        SkillVersionInput.Value = "1.0.0";
        SkillTagsInput.Value = "";
        SkillAllowedToolsInput.Value = "";
        SkillBodyInput.Value = "";
        SkillEditorOpen.Value = true;
    }

    public void EditSkill(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var skill = SkillList.Value.Find(s => s.Source == SkillSource.User && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (skill is null)
        {
            AddLog("warn", "只能编辑自定义 Skill，内置技能为只读。");
            return;
        }
        ActiveTab.Value = "skills";
        ViewingSkillName.Value = "";
        ConfirmDeleteSkillName.Value = "";
        EditingSkillName.Value = skill.Name;
        SkillNameInput.Value = skill.Name;
        SkillTitleInput.Value = skill.Title;
        SkillDescriptionInput.Value = skill.Description;
        SkillCategoryInput.Value = skill.Category;
        SkillVersionInput.Value = skill.Version;
        SkillTagsInput.Value = string.Join(", ", skill.Tags);
        SkillAllowedToolsInput.Value = skill.AllowedTools ?? "";
        SkillBodyInput.Value = skill.Body;
        SkillEditorOpen.Value = true;
    }

    public void CancelSkillEdit()
    {
        SkillEditorOpen.Value = false;
        EditingSkillName.Value = "";
    }

    public void SaveSkill()
    {
        try
        {
            string id = SkillRegistry.NormalizeSkillId(SkillNameInput.Value);
            if (id.Length == 0)
            {
                AddLog("warn", "请填写技能标识（只能包含中英文、数字、- _ .），例如 my-dialogue-polish。");
                return;
            }
            string editing = EditingSkillName.Value ?? "";
            bool builtinConflict = SkillList.Value.Any(s =>
                s.Source == SkillSource.BuiltIn && string.Equals(s.Name, id, StringComparison.OrdinalIgnoreCase));
            if (builtinConflict)
            {
                AddLog("warn", $"技能标识「{id}」与内置技能重名，请更换标识。");
                return;
            }
            bool userConflict = SkillList.Value.Any(s =>
                s.Source == SkillSource.User
                && string.Equals(s.Name, id, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(s.Name, editing, StringComparison.OrdinalIgnoreCase));
            if (userConflict)
            {
                AddLog("warn", $"已存在同名自定义 Skill「{id}」，请直接编辑它或更换标识。");
                return;
            }

            string title = (SkillTitleInput.Value ?? "").Trim();
            if (title.Length == 0) title = id;
            string body = (SkillBodyInput.Value ?? "").Trim();
            if (body.Length == 0)
            {
                AddLog("warn", "请填写技能指令正文，说明这个 Skill 的执行步骤与要求。");
                return;
            }
            string[] tags = (SkillTagsInput.Value ?? "")
                .Split(new[] { ',', '，', '、', ';', '；' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim())
                .Where(t => t.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            string content = SkillRegistry.BuildSkillDocument(
                id,
                title,
                SkillDescriptionInput.Value,
                SkillVersionInput.Value,
                SkillCategoryInput.Value,
                tags,
                body,
                SkillAllowedToolsInput.Value);

            var saved = Skills.SaveUserSkill(id, content);
            if (editing.Length > 0 && !string.Equals(editing, id, StringComparison.OrdinalIgnoreCase))
                Skills.DeleteUserSkill(editing);

            SkillEditorOpen.Value = false;
            EditingSkillName.Value = "";
            ConfirmDeleteSkillName.Value = "";
            RefreshSkills();
            ViewingSkillName.Value = saved.Name;
            AddLog("success", $"已保存自定义 Skill「{saved.Title}」（{saved.Name}），对话时会自动参与技能匹配。");
            try { Toasts.Success("Skill 已保存", $"「{saved.Title}」已生效，可在对话中自动匹配使用。"); } catch { }
        }
        catch (Exception ex)
        {
            AddLog("error", "保存 Skill 失败：" + ex.Message);
            try { Toasts.Error("保存 Skill 失败", ex.Message); } catch { }
        }
    }

    public void RequestDeleteSkill(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        ConfirmDeleteSkillName.Value = name;
    }

    public void CancelDeleteSkill() => ConfirmDeleteSkillName.Value = "";

    public void ConfirmDeleteSkill(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            bool removed = Skills.DeleteUserSkill(name);
            if (removed)
            {
                AddLog("success", $"已删除自定义 Skill「{name}」。");
                try { Toasts.Info("Skill 已删除", $"「{name}」已从用户技能目录移除。"); } catch { }
            }
            else
            {
                AddLog("warn", $"未找到自定义 Skill「{name}」，内置技能不可删除。");
            }
        }
        catch (Exception ex)
        {
            AddLog("error", "删除 Skill 失败：" + ex.Message);
            try { Toasts.Error("删除 Skill 失败", ex.Message); } catch { }
        }
        if (string.Equals(EditingSkillName.Value, name, StringComparison.OrdinalIgnoreCase))
        {
            SkillEditorOpen.Value = false;
            EditingSkillName.Value = "";
        }
        if (string.Equals(ViewingSkillName.Value, name, StringComparison.OrdinalIgnoreCase))
            ViewingSkillName.Value = "";
        ConfirmDeleteSkillName.Value = "";
        RefreshSkills();
    }

    public void ReloadSkills()
    {
        Skills.Reload();
        RefreshSkills();
        if (!string.IsNullOrWhiteSpace(ViewingSkillName.Value) && ViewedSkill() is null)
            ViewingSkillName.Value = "";
        AddLog("info", $"技能库已重新载入：内置 {BuiltinSkillCount()} 个，自定义 {UserSkillCount()} 个。");
    }

    public void OpenUserSkillsFolder()
    {
        try
        {
            Directory.CreateDirectory(Skills.UserSkillsDir);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Skills.UserSkillsDir + "\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AddLog("warn", "无法打开技能目录：" + ex.Message);
        }
    }
}

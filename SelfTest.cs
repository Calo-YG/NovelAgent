using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using NovelAgent.Components;
using NovelAgent.Models;
using NovelAgent.Services;
using Pi.Ai;

namespace NovelAgent;

/// <summary>
/// 无界面自测：以 `--selftest` 运行，覆盖数据层、校验器、技能库与整条小说生产流水线。
/// </summary>
public static class SelfTest
{
    static int _pass;
    static int _fail;
    static readonly List<string> _failures = new();

    public static async Task<int> RunAsync()
    {
        string root = Path.Combine(Path.GetTempPath(), "novelagent-selftest-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);

            // 与正式运行共用同一套依赖注入注册，只是把路径指向临时目录。
            using var provider = StudioServiceCollectionExtensions.BuildStudioProvider(StudioOptions.ForRoot(root));
            var store = provider.GetRequiredService<BookWorkspaceStore>();
            var chapters = provider.GetRequiredService<ChapterFileService>();
            var memory = provider.GetRequiredService<MemoryStore>();
            var llm = provider.GetRequiredService<LlmService>();
            var pipeline = provider.GetRequiredService<NovelPipeline>();
            var skills = provider.GetRequiredService<SkillRegistry>();

            TestJson();
            TestGenres();
            TestWorkspace(store, chapters);
            TestValidator();
            TestPrompts();
            TestSkills(skills);
            TestLlm(llm);
            TestLlmFeatures(llm);
            await TestFauxAndDeferred();
            await TestMcp(root);
            await TestLlmStreaming(root);
            await TestLlmAnthropicStreaming(root);
            TestProfiles(root);
            TestMemory(memory, store);
            TestMarkdown();
            TestTools(store, chapters, memory, root);
            await TestPipeline(store, chapters, memory, pipeline);
            await TestChatAgent(provider, store);
            await TestChapterTools(provider, store);
            await TestAgentExtraTools(provider, store);
            await TestBots(provider, store);
            TestBookRoot(provider, store);
            TestSkillState(provider);
            await TestStyleTraining(provider, store);
            await TestDeconstruction(provider, store);
            TestLoreEditing(provider, store);
            await TestWebBookExplore(provider, store);
            await TestSelfCheck(provider, store);
            TestDependencyInjection(provider, root);

            Console.WriteLine();
            Console.WriteLine($"===== 自测结果：通过 {_pass}，失败 {_fail} =====");
            foreach (var f in _failures) Console.WriteLine("  [FAIL] " + f);
            return _fail == 0 ? 0 : 1;
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { /* 忽略清理失败 */ }
        }
    }

    static void TestMarkdown()
    {
        Console.WriteLine("[Markdown 正文渲染]");
        const string md = "# 大纲\n\n## 第一卷\n\n这是**粗体**与*斜体*，还有`行内代码`和[链接](https://example.com)。\n\n- 第一条\n  - 子条目\n1. 有序项\n- [x] 已完成\n\n> 引用一句\n\n```json\n{\"a\":1}\n```\n\n| 人物 | 性格 |\n| --- | --- |\n| 林砚 | 沉默 |\n\n---\n";
        var blocks = MarkdownParser.Parse(md);
        Check("解析标题", blocks.Exists(b => b.IsHeading && b.Level == 1 && b.Text == "大纲") && blocks.Exists(b => b.IsHeading && b.Level == 2 && b.Text == "第一卷"));
        var para = blocks.Find(b => b.IsParagraph && b.Text.Contains("粗体"));
        Check("解析段落", para is not null);
        Check("解析粗体", para!.Inlines.Exists(r => r.Bold && r.Text == "粗体"));
        Check("解析斜体", para.Inlines.Exists(r => r.Italic && r.Text == "斜体"));
        Check("解析行内代码", para.Inlines.Exists(r => r.Code && r.Text == "行内代码"));
        Check("解析链接", para.Inlines.Exists(r => r.Link && r.Text == "链接"));
        Check("解析无序列表", blocks.Exists(b => b.IsListItem && b.Marker == "•" && b.Text == "第一条"));
        Check("解析嵌套列表", blocks.Exists(b => b.IsListItem && b.Level == 1 && b.Text == "子条目"));
        Check("解析有序列表", blocks.Exists(b => b.IsOrderedItem && b.Marker == "1." && b.Text == "有序项"));
        Check("解析任务列表", blocks.Exists(b => b.IsListItem && b.Marker == "☑" && b.Text == "已完成"));
        Check("解析引用", blocks.Exists(b => b.IsQuote && b.Text == "引用一句"));
        var code = blocks.Find(b => b.IsCode);
        Check("解析代码块", code is not null && code!.Language == "json" && code.Text.Contains("\"a\":1"));
        var table = blocks.Find(b => b.IsTable);
        Check("解析表格", table is not null && table!.TableRows.Count == 2 && table.TableRows[0].Header && table.TableRows[1].Cells.Count == 2);
        Check("解析分隔线", blocks.Exists(b => b.IsDivider));
        var setext = MarkdownParser.Parse("标题\n===");
        Check("解析 Setext 标题", setext.Count == 1 && setext[0].IsHeading && setext[0].Level == 1);
    }

    static void TestDependencyInjection(IServiceProvider provider, string root)
    {
        Console.WriteLine("[依赖注入]");
        Check("解析工作区存储", provider.GetRequiredService<BookWorkspaceStore>() is not null);
        Check("服务注册为单例", ReferenceEquals(provider.GetRequiredService<NovelPipeline>(), provider.GetRequiredService<NovelPipeline>()));
        Check("导出路径来自 StudioOptions", provider.GetRequiredService<BookExportService>().ExportDir == Path.Combine(root, "exports"));

        var filters = provider.GetRequiredService<ChapterFilterService>();
        Check("章节筛选规范化", filters.Normalize("draft") == "draft" && filters.Normalize("bogus") == "all");
        Check("章节筛选指令解析", filters.ParseCommandArg("草稿") == "draft" && filters.ParseCommandArg("???") == "");
        Check("字数偏短筛选", filters.Normalize("short") == "short" &&
            filters.Matches(new ChapterFileInfo { WordCount = 2000 }, "short", 3000) &&
            !filters.Matches(new ChapterFileInfo { WordCount = 3000 }, "short", 3000));
        Check("字数偏长筛选", filters.Normalize("long") == "long" &&
            filters.Matches(new ChapterFileInfo { WordCount = 4000 }, "long", 3000) &&
            !filters.Matches(new ChapterFileInfo { WordCount = 3000 }, "long", 3000));
        Check("字数筛选指令解析", filters.ParseCommandArg("偏短") == "short" && filters.ParseCommandArg("偏长") == "long");
        Check("章节状态文案", ChapterStatusText.Of(ChapterStatus.Approved) == "已批准");

        var layout = provider.GetRequiredService<WorkspaceLayout>();
        layout.Resize(0, 20);
        layout.SetDragging(false);
        Check("布局宽度持久化", Math.Abs(provider.GetRequiredService<AppConfigStore>().Config.WorkspaceSizes[0] - 20) < 0.001);

        var overviews = provider.GetRequiredService<BookOverviewFactory>();
        var books = provider.GetRequiredService<BookWorkspaceStore>().ListBooks();
        var overview = books.Count > 0 ? overviews.Build(books[0], books[0].Id) : null;
        Check("作品概览生成", overview is not null && overview!.IsSelected && overview.GenreLabel.Length > 0);
        Check("作品概览目标字数", overview is not null &&
            overview!.TargetWordCount == overview.Book.TargetWordCount &&
            overview.TargetChapterCount == overview.Book.EffectiveTargetChapterCount &&
            overview.WordsPerChapter == overview.Book.EffectiveWordsPerChapter &&
            overview.TargetWordsText.Length > 0 && overview.TargetSummaryText.Contains("每章约") &&
            overview.TargetChaptersText.Contains("章") &&
            overview.WordProgressPercent >= 0 && overview.WordProgressText.Contains("%"));

        try
        {
            var state = provider.GetRequiredService<StudioState>();
            Check("解析工作台状态", state.Pipeline is not null && state.Exporter is not null && state.WorkspaceSidebarSize > 0);
        }
        catch (Exception ex)
        {
            Check("解析工作台状态", false, ex.Message);
        }
    }

    static void Check(string name, bool ok, string detail = "")
    {
        if (ok)
        {
            _pass++;
            Console.WriteLine($"  [PASS] {name}");
        }
        else
        {
            _fail++;
            _failures.Add(name + (string.IsNullOrEmpty(detail) ? "" : " — " + detail));
            Console.WriteLine($"  [FAIL] {name} {detail}");
        }
    }

    static void TestJson()
    {
        Console.WriteLine("[JsonUtil]");
        var book = new Book { Id = "b1", Title = "测试", Genre = "xuanhuan", Tags = { "a", "b" } };
        var json = JsonUtil.Serialize(book);
        var back = JsonUtil.Deserialize<Book>(json);
        Check("Book 序列化往返", back is not null && back!.Title == "测试" && back.Tags.Count == 2);

        string fenced = "```json\n{\"score\": 90}\n```";
        Check("ExtractJson 剥离代码块", JsonUtil.ExtractJson(fenced) == "{\"score\": 90}");
    }

    static void TestGenres()
    {
        Console.WriteLine("[GenreLibrary]");
        Check("题材数量", GenreLibrary.All.Count == 7);
        Check("获取玄幻", GenreLibrary.Get("xuanhuan").Name == "玄幻");
        Check("未知题材回退", GenreLibrary.Get("nope").Id == "general");
    }

    static void TestWorkspace(BookWorkspaceStore store, ChapterFileService chapters)
    {
        Console.WriteLine("[BookWorkspaceStore]");
        var book = store.CreateBook(new Book { Title = "试稿", Genre = "xuanhuan", Premise = "复仇故事" });
        Check("创建作品", !string.IsNullOrEmpty(book.Id) && store.BookExists(book.Id));
        Check("作品列表", store.ListBooks().Count == 1);
        Check("文档生成", store.ReadOutline(book.Id).Contains("试稿"));
        Check("规则生成", store.ReadBookRules(book.Id).Contains("禁忌"));
        Check("默认目标字数", book.TargetWordCount == 300000 && book.EffectiveTargetChapterCount == 100 && book.EffectiveWordsPerChapter == 3000);

        var targetBook = store.CreateBook(new Book { Title = "目标测试", TargetChapterCount = 120, WordsPerChapter = 2500 });
        var targetLoaded = store.LoadBook(targetBook.Id);
        Check("目标字数持久化", targetLoaded is not null && targetLoaded!.TargetChapterCount == 120 && targetLoaded.WordsPerChapter == 2500 && targetLoaded.TargetWordCount == 300000);
        Check("目标字数格式化", BookOverviewFactory.FormatWordCount(300000) == "30 万字" && BookOverviewFactory.FormatWordCount(2500) == "2,500 字" && BookOverviewFactory.FormatWordCount(125000000) == "1.25 亿字");
        store.DeleteBook(targetBook.Id);

        Console.WriteLine("[ChapterFileService]");
        var ch = chapters.CreateChapter(book.Id, 1, "第一章", "正文内容一");
        Check("创建章节", ch.Number == 1 && chapters.ChapterExists(book.Id, 1));
        Check("下一章号", chapters.GetNextChapterNumber(book.Id) == 2);

        var read = chapters.ReadChapter(book.Id, 1);
        Check("读取章节", read is not null && read!.Content == "正文内容一");

        var info = chapters.ListChapters(book.Id);
        Check("章节列表", info.Count == 1 && info[0].WordCount == 5);

        Check("重命名", chapters.RenameChapter(book.Id, 1, "开篇"));

        var serialized = chapters.SerializeChapter(chapters.ReadChapter(book.Id, 1)!);
        var (meta, body) = ChapterFileService.ParseFrontmatter(serialized);
        Check("序列化往返", meta["title"] == "开篇" && body.Trim() == "正文内容一");

        string export = Path.Combine(Path.GetTempPath(), "export-" + Guid.NewGuid().ToString("N") + ".md");
        chapters.ExportBook(book.Id, export);
        Check("导出全书", File.Exists(export) && File.ReadAllText(export).Contains("开篇"));
        File.Delete(export);
    }

    static void TestValidator()
    {
        Console.WriteLine("[DeterministicValidator]");
        var book = new Book { Title = "试稿", WordsPerChapter = 3000 };
        var genre = GenreLibrary.Get("xuanhuan");

        string dirty = "他感到非常震撼，全场震惊，鸦雀无声。\n\n" +
                       "他仿佛忽然明白了什么，竟然流下了眼泪，突然又笑了，似乎一切都明白了。\n\n" +
                       "这不是结束，而是新的开始。\n\n" +
                       "他用了——很多力气。\n\n" +
                       "他走了。他来了。他看了。他笑了。";
        var result = DeterministicValidator.Validate(dirty, book, genre, "");
        Check("命中禁用句式", result.Issues.Exists(i => i.Rule == "禁用句式"));
        Check("命中破折号", result.Issues.Exists(i => i.Rule == "破折号禁用"));
        Check("命中集体反应", result.Issues.Exists(i => i.Rule == "集体反应套话"));
        Check("存在严重问题", result.HasErrors);

        string clean = "夜色压下来，城东的老巷子已经空了大半。\n\n林砚贴着墙根往前走，脚步很轻。\n\n巷子尽头有两个人压着嗓子说话，声音又闷又急。";
        var cleanResult = DeterministicValidator.Validate(clean, book, genre, "");
        Check("干净文本无错误", !cleanResult.HasErrors);

        var rules = DeterministicValidator.ParseBookRules(BookWorkspaceStore.DefaultBookRules("试稿"));
        Check("解析本书规则", rules.Forbidden.Count > 0 && rules.FatiguedWords.Count > 0);
    }

    static void TestPrompts()
    {
        Console.WriteLine("[PromptTemplates]");
        var book = new Book { Title = "试稿", Genre = "xuanhuan", Premise = "复仇", TargetChapterCount = 100, WordsPerChapter = 3000 };
        var genre = GenreLibrary.Get("xuanhuan");
        Check("写手提示词", PromptTemplates.WriterPrompt(book, genre, "大纲", "记忆", "文风", "规则", 1, "第一章", null, null).Contains("第 1 章"));
        Check("审校提示词", PromptTemplates.AuditorPrompt(book, genre, 1, "正文", "记忆", "规则").Contains("score"));
        Check("记忆提示词", PromptTemplates.MemoryExtractionPrompt(book, 1, "第一章", "正文", "{}").Contains("summary"));
        Check("写手提示词含人物自生长约束", PromptTemplates.WriterPrompt(book, genre, "大纲", "记忆", "文风", "规则", 1, "第一章", null, null).Contains("人物自生长约束"));
        Check("审校提示词含说话方式辨识度", PromptTemplates.AuditorPrompt(book, genre, 1, "正文", "记忆", "规则").Contains("说话方式辨识度"));
        Check("记忆提示词含人物成长结构", PromptTemplates.MemoryExtractionPrompt(book, 1, "第一章", "正文", "{}").Contains("characterGrowth"));
        Check("人物提示词含说话方式与行为模式", PromptTemplates.CharactersPrompt(book, genre, "大纲", "").Contains("说话方式") && PromptTemplates.CharactersPrompt(book, genre, "大纲", "").Contains("行为模式"));
        Check("对话提示词含人物自生长工具", PromptTemplates.ChatSystemPrompt(book, genre, "状态", null).Contains("update_character"));
        var parsed = CharacterMarkdownParser.Parse(LlmMockCharactersSample());
        Check("解析人物设定 Markdown", parsed.Count >= 1 && parsed[0].Name == "林砚" && parsed[0].Traits.Count >= 2, $"人数 {parsed.Count}");
        Check("解析说话方式与行为模式", parsed.Count >= 1 && parsed[0].Voice.Tone.Length > 0 && parsed[0].BehaviorPatterns.Count >= 2, $"voice={parsed.FirstOrDefault()?.Voice.Summary()}");
    }

    static void TestSkills(SkillRegistry skills)
    {
        Console.WriteLine("[SkillRegistry]");
        Check("内置技能加载", skills.Skills.Count >= 8, $"实际 {skills.Skills.Count}");
        var pipeline = skills.Get("full-pipeline");
        Check("获取 full-pipeline", pipeline is not null && pipeline!.Category == "core");
        Check("技能提示词", SkillRegistry.BuildSkillPrompt(pipeline!).Contains("full-pipeline"));
        var builtIns = skills.Skills.Where(s => s.Source == SkillSource.BuiltIn).ToList();
        Check("内置技能元数据完整", builtIns.Count >= 8 && builtIns.All(s =>
            !string.IsNullOrWhiteSpace(s.Name) && !string.IsNullOrWhiteSpace(s.Title)
            && !string.IsNullOrWhiteSpace(s.Description) && s.Body.Length >= 150));
        Check("内置技能含中文触发标签", builtIns.All(s => s.Tags.Any(t => t.Any(ch => ch >= 0x4e00))));
        string[] legacyTools =
        {
            "get_book_context", "get_memory_context", "get_character", "save_outline", "save_world_setting",
            "save_characters", "save_book_rules", "update_character_state", "update_character_arc",
            "add_foreshadowing", "resolve_foreshadowing", "record_chapter_summary",
            "add_memory", "add_timeline_event", "search_memory", "check_memory_consistency",
        };
        var stale = new List<string>();
        foreach (var s in builtIns)
            foreach (var t in legacyTools)
                if (s.Body.Contains(t, StringComparison.Ordinal) || s.Description.Contains(t, StringComparison.Ordinal))
                    stale.Add(s.Name + ":" + t);
        Check("内置技能不再引用不存在的工具", stale.Count == 0, string.Join(", ", stale));
        Check("内置技能引用真实工具", builtIns.Exists(s => s.Name == "full-pipeline" && s.Body.Contains("run_pipeline"))
            && builtIns.Exists(s => s.Name == "chapter-writer" && s.Body.Contains("write_chapter"))
            && builtIns.Exists(s => s.Name == "character-arc" && s.Body.Contains("update_character"))
            && builtIns.Exists(s => s.Name == "novel-studio" && s.Body.Contains("read_doc")));

        string auditSchemaJson = StructuredOutput.ArgumentsToJson(StructuredOutput.ToSchemaDictionary(StructuredOutput.AuditSchema)) ?? "";
        Check("审校 Schema 数值字段保持为数字", auditSchemaJson.Contains("\"minimum\":0") && auditSchemaJson.Contains("\"maximum\":100")
            && !auditSchemaJson.Contains("\"minimum\":\"") && !auditSchemaJson.Contains("\"maximum\":\""), auditSchemaJson);
        string memorySchemaJson = StructuredOutput.ArgumentsToJson(StructuredOutput.ToSchemaDictionary(StructuredOutput.MemorySchema)) ?? "";
        Check("记忆 Schema 可序列化", memorySchemaJson.StartsWith("{\"type\":\"object\"") && memorySchemaJson.Contains("\"characterGrowth\"") && memorySchemaJson.Contains("\"foreshadowing\""));

        Check("规范化技能标识", SkillRegistry.NormalizeSkillId(" My Skill! ") == "My-Skill"
            && SkillRegistry.NormalizeSkillId("!!!") == ""
            && SkillRegistry.NormalizeSkillId("对白打磨") == "对白打磨");
        string doc = SkillRegistry.BuildSkillDocument(
            "my-polish", "对白打磨", "让对白更自然", "1.2.0", "editing",
            new[] { "dialogue", "style" }, "## 步骤\n1. 读取章节。\n2. 调整对白。", "read_chapter, update_chapter");
        var saved = skills.SaveUserSkill("my-polish", doc);
        Check("保存自定义技能", saved.Name == "my-polish" && saved.Title == "对白打磨" && saved.Description == "让对白更自然"
            && saved.Category == "editing" && saved.Version == "1.2.0"
            && saved.Tags.Contains("style") && saved.AllowedTools == "read_chapter, update_chapter"
            && saved.Source == SkillSource.User);
        Check("自定义技能出现在技能库", skills.Skills.Any(s => s.Source == SkillSource.User && s.Name == "my-polish"));
        Check("自定义技能提示词", SkillRegistry.BuildSkillPrompt(saved).Contains("调整对白"));
        Check("删除自定义技能", skills.DeleteUserSkill("my-polish") && skills.Get("my-polish") is null);
    }

    static void TestSkillState(IServiceProvider provider)
    {
        Console.WriteLine("[自定义 Skill 工作台]");
        var state = provider.GetRequiredService<StudioState>();
        int before = state.SkillList.Value.Count;

        state.NewSkill();
        Check("打开新建 Skill 表单", state.SkillEditorOpen.Value && state.ActiveTab.Value == "skills" && state.EditingSkillName.Value == "");

        state.SkillNameInput.Value = "!!!";
        state.SaveSkill();
        Check("Skill 标识必须合法", state.SkillEditorOpen.Value && state.SkillList.Value.Count == before);

        state.SkillNameInput.Value = "full-pipeline";
        state.SkillBodyInput.Value = "测试";
        state.SaveSkill();
        Check("禁止与内置 Skill 重名", state.SkillEditorOpen.Value && state.SkillList.Value.Count == before);

        state.SkillNameInput.Value = " my dialogue ";
        state.SkillTitleInput.Value = "对白打磨";
        state.SkillDescriptionInput.Value = "让对白更自然";
        state.SkillCategoryInput.Value = "editing";
        state.SkillVersionInput.Value = "1.1.0";
        state.SkillTagsInput.Value = "dialogue, style";
        state.SkillAllowedToolsInput.Value = "read_chapter, update_chapter";
        state.SkillBodyInput.Value = "## 步骤\n1. 读取章节对白。\n2. 调整语气与潜台词。";
        state.SaveSkill();
        var created = state.SkillList.Value.Find(s => s.Name == "my-dialogue");
        Check("创建自定义 Skill", created is not null && created!.Title == "对白打磨" && created.Source == SkillSource.User
            && created.Category == "editing" && created.Version == "1.1.0" && created.Tags.Count == 2 && created.AllowedTools == "read_chapter, update_chapter");
        Check("自定义 Skill 分组计数", state.UserSkillItems().Exists(s => s.Name == "my-dialogue") && state.UserSkillCount() == 1 && state.HasUserSkills());
        Check("新建后关闭表单", !state.SkillEditorOpen.Value);
        Check("自定义 Skill 文件写入用户目录", File.Exists(Path.Combine(state.Skills.UserSkillsDir, "my-dialogue", "SKILL.md")));
        Check("保存后自动展示 Skill", state.IsViewingSkill("my-dialogue") && state.ViewedSkillEditable() && state.ViewedSkillBody().Contains("读取章节对白"));

        state.ViewSkill("full-pipeline");
        Check("查看内置 Skill 内容", state.HasViewedSkill() && state.ViewedSkillName() == "full-pipeline"
            && state.ViewedSkillBody().Contains("run_pipeline") && !state.ViewedSkillEditable());
        state.CloseSkillView();
        Check("关闭 Skill 查看", !state.HasViewedSkill() && state.ViewingSkillName.Value == "");

        state.EditSkill("my-dialogue");
        Check("编辑 Skill 表单回填", state.SkillEditorOpen.Value && state.EditingSkillName.Value == "my-dialogue"
            && state.SkillTitleInput.Value == "对白打磨" && state.SkillBodyInput.Value.Contains("读取章节对白"));
        state.SkillNameInput.Value = "my-dialogue-v2";
        state.SkillTitleInput.Value = "对白打磨·改";
        state.SaveSkill();
        Check("保存并重命名 Skill", state.SkillList.Value.Exists(s => s.Name == "my-dialogue-v2" && s.Title == "对白打磨·改")
            && !state.SkillList.Value.Exists(s => s.Name == "my-dialogue")
            && !Directory.Exists(Path.Combine(state.Skills.UserSkillsDir, "my-dialogue")));

        state.EditSkill("full-pipeline");
        Check("内置 Skill 不可编辑", !state.SkillEditorOpen.Value);

        state.RequestDeleteSkill("my-dialogue-v2");
        Check("进入删除确认", state.IsConfirmingDeleteSkill("my-dialogue-v2"));
        state.CancelDeleteSkill();
        Check("取消删除保留 Skill", state.SkillList.Value.Exists(s => s.Name == "my-dialogue-v2") && !state.IsConfirmingDeleteSkill("my-dialogue-v2"));
        state.RequestDeleteSkill("my-dialogue-v2");
        state.ConfirmDeleteSkill("my-dialogue-v2");
        Check("删除自定义 Skill", state.UserSkillCount() == 0 && !state.Skills.Skills.Any(s => s.Source == SkillSource.User && s.Name == "my-dialogue-v2"));
        Check("删除后关闭 Skill 查看", !state.HasViewedSkill());
        state.ReloadSkills();
        Check("重新载入技能库", state.SkillList.Value.Count == state.Skills.Skills.Count && state.SkillCount() >= 9);
    }

    static async Task TestStyleTraining(IServiceProvider provider, BookWorkspaceStore store)
    {
        Console.WriteLine("[文风训练]");
        var chapters = provider.GetRequiredService<ChapterFileService>();
        var styleService = provider.GetRequiredService<StyleTrainingService>();
        var state = provider.GetRequiredService<StudioState>();
        var book = store.CreateBook(new Book { Title = "文风训练测试", Genre = "xuanhuan", Premise = "冷峻短句的风格样本" });
        chapters.CreateChapter(book.Id, 1, "雪夜", "雪落下来的时候，城门口只剩一盏灯。林砚把伞压低，听见身后有人踏雪而来。\n\n“你迟到了。”他说。\n\n来人没有回答，只把一枚旧铜牌放在石阶上。");
        chapters.CreateChapter(book.Id, 2, "旧牌", "铜牌上的雪很快化了。林砚用指腹擦过刻痕，忽然听见城墙那边传来三声钟响。\n\n“走吧。”他把铜牌收进袖中，“天亮前必须出城。”");

        var empty = await styleService.TrainAsync(book.Id, new StyleTrainingRequest());
        Check("文风训练要求有效样本", !empty.Success && empty.Error.Length > 0);

        var fresh = await styleService.TrainAsync(book.Id, new StyleTrainingRequest
        {
            ChapterNumbers = new List<int> { 1, 2 },
            Directives = "冷峻克制，短句为主，少形容词",
            MergeExisting = false,
        });
        Check("文风训练生成指南", fresh.Success && fresh.Guide.StartsWith("# 文风指南") && fresh.Guide.Contains("写作执行清单"), fresh.Error);
        Check("文风训练记录样本数量", fresh.SampleChars > 50 && fresh.UsedChapters.Count == 2 && fresh.ReferenceChars == 0);
        Check("文风指南写入作品文件", store.ReadStyleGuide(book.Id).Contains("写作执行清单") && store.LoadBook(book.Id)!.StyleGuide.Contains("写作执行清单"));
        var summary1 = store.ReadStyleTraining(book.Id);
        Check("文风训练摘要持久化", summary1 is not null && summary1!.Mode == "fresh" && summary1.SampleChapters.Count == 2 && summary1.Headline.Length > 0);

        var loadedBook = store.LoadBook(book.Id)!;
        var genre = GenreLibrary.Get(book.Genre);
        string writerPrompt = PromptTemplates.WriterPrompt(loadedBook, genre, "大纲", "记忆", store.ReadStyleGuide(book.Id), "规则", 3, "第三章", null, null);
        Check("写手提示词注入文风指南", writerPrompt.Contains("## 文风指南") && writerPrompt.Contains("写作执行清单"));
        string reviserPrompt = PromptTemplates.ReviserPrompt(loadedBook, genre, 1, "正文", "问题", RevisionMode.SpotFix, "规则", 0, store.ReadStyleGuide(book.Id));
        Check("修订提示词注入文风指南", reviserPrompt.Contains("文风指南（修订时必须保持）") && reviserPrompt.Contains("写作执行清单"));
        Check("文风训练提示词", PromptTemplates.StyleTrainSystemPrompt(loadedBook, genre, store.ReadStyleGuide(book.Id), true, "短句").Contains("文风训练师")
            && PromptTemplates.StyleTrainUserPrompt("样本正文").Contains("样本正文"));

        var reference = new string('风', 100) + "夜色里有人提灯走过长街，灯火在雨后泛着冷光。";
        var merge = await styleService.TrainAsync(book.Id, new StyleTrainingRequest
        {
            ReferenceText = reference,
            Directives = "保留原有短句风格",
            MergeExisting = true,
        });
        Check("参考文本融合训练", merge.Success && merge.ReferenceChars > 100 && merge.UsedChapters.Count == 0);
        var summary2 = store.ReadStyleTraining(book.Id);
        Check("融合训练更新摘要", summary2 is not null && summary2!.Mode == "merge" && summary2.ReferenceChars > 100 && summary2.SampleChapters.Count == 0);

        state.SelectBook(book.Id);
        Check("工作台加载文风训练数据", state.HasStyleGuide() && state.HasStyleTrainingSummary() && state.StyleTrainingBadgeText() == "已训练");
        Check("文风取样章节默认最近三章", state.StyleSampleChaptersInput.Value == "1, 2", state.StyleSampleChaptersInput.Value);
        state.GoStyleTraining();
        Check("文风训练独立功能页", state.IsStyleTab() && state.StyleMenuClass().Contains("is-selected") && state.ActiveTab.Value == "style" && !state.IsBookTab());
        state.FillRecentStyleChapters();
        Check("填入最近章节按钮", state.StyleSampleChaptersInput.Value == "1, 2");
        state.SetStyleTrainMode("fresh");
        state.StyleDirectivesInput.Value = "保持冷峻短句";
        state.StyleReferenceTextInput.Value = "";
        state.StartStyleTraining();
        for (int i = 0; i < 200 && (state.Busy.Value || state.StyleTrainingActive.Value); i++) await Task.Delay(20);
        Check("工作台文风训练完成", !state.StyleTrainingActive.Value && !state.Busy.Value && state.StyleGuideText.Value.Contains("# 文风指南"));
        Check("工作台文风训练摘要同步", state.StyleTraining.Value is not null && state.StyleTraining.Value!.Mode == "fresh" && state.StyleTrainingStatusText().Contains("训练完成"));
        Check("文风面板提示", state.StylePaneHint().Contains("文风指南") && state.StyleButtonText().Length > 0);
    }

    static async Task TestDeconstruction(IServiceProvider provider, BookWorkspaceStore store)
    {
        Console.WriteLine("[拆书]");
        var chapters = provider.GetRequiredService<ChapterFileService>();
        var deconstructor = provider.GetRequiredService<BookDeconstructionService>();
        var state = provider.GetRequiredService<StudioState>();
        var book = store.CreateBook(new Book { Title = "拆书测试", Genre = "xuanhuan", Premise = "旧案与青铜信物" });
        chapters.CreateChapter(book.Id, 1, "夜探", "雨声压住了长街。林砚贴着墙根停下，听见屋里有人压低声音谈一笔旧物交易。\n\n“今晚之后，谁也别再提七年前的事。”\n\n他握紧袖中的青铜信物，指节发白。");
        chapters.CreateChapter(book.Id, 2, "旧识", "旧识坐在灯下，替他倒了一碗冷茶。\n\n“你回来得太巧。”旧识说，“他们明天就到。”\n\n林砚没有喝茶，只把一张折好的纸推过桌面，纸上写着交易暗号。");

        var empty = await deconstructor.DeconstructAsync(book.Id, new DeconstructionRequest());
        Check("拆书要求有效内容", !empty.Success && empty.Error.Length > 0);

        var result = await deconstructor.DeconstructAsync(book.Id, new DeconstructionRequest
        {
            ChapterNumbers = new List<int> { 1, 2 },
            Focus = "悬疑节奏",
        });
        Check("拆书生成报告", result.Success && result.Report.StartsWith("# 拆书报告") && result.Report.Contains("可复用模板"), result.Error);
        Check("拆书记录样本范围", result.UsedChapters.Count == 2 && result.SampleChars > 100 && result.ReferenceChars == 0);
        Check("拆书摘要内容", result.Summary is not null && result.Summary!.SourceChapters.Count == 2 && result.Summary.Headline.Length > 0 && result.Summary.Focus == "悬疑节奏");
        Check("拆书报告写入作品文件", store.ReadDeconstruction(book.Id).Contains("可复用模板"));
        var summary = store.ReadDeconstructionSummary(book.Id);
        Check("拆书摘要持久化", summary is not null && summary!.Model.Length > 0 && summary.SourceChapters.Count == 2);

        string reference = new string('风', 120) + "夜色里有人提灯走过长街，灯火在雨后泛着冷光，脚步声却越来越近。";
        var refResult = await deconstructor.DeconstructAsync(book.Id, new DeconstructionRequest
        {
            ReferenceTitle = "参考书目",
            ReferenceText = reference,
            Focus = "黄金三章",
        });
        Check("参考文本拆书", refResult.Success && refResult.ReferenceChars >= 120 && refResult.UsedChapters.Count == 0);
        var summary2 = store.ReadDeconstructionSummary(book.Id);
        Check("参考书拆书更新摘要", summary2 is not null && summary2!.ReferenceTitle == "参考书目" && summary2.Focus == "黄金三章" && summary2.SourceChapters.Count == 0);

        var loadedBook = store.LoadBook(book.Id)!;
        var genre = GenreLibrary.Get(book.Genre);
        string systemPrompt = PromptTemplates.DeconstructSystemPrompt(loadedBook, genre, "参考书目", "节奏");
        Check("拆书提示词", systemPrompt.Contains("拆书师") && systemPrompt.Contains("拆书报告") && systemPrompt.Contains("参考书目") && systemPrompt.Contains("节奏"));
        Check("拆书用户提示词", PromptTemplates.DeconstructUserPrompt("样本正文").Contains("样本正文"));
        string deconText = store.ReadDeconstruction(book.Id);
        string writerWithDecon = PromptTemplates.WriterPrompt(loadedBook, genre, "大纲", "记忆", "文风", "规则", 3, "第三章", null, null, 0, deconText);
        Check("写手提示词注入拆书报告", writerWithDecon.Contains("拆书参考") && writerWithDecon.Contains("可复用模板"));
        string reviserWithDecon = PromptTemplates.ReviserPrompt(loadedBook, genre, 1, "正文", "问题", RevisionMode.SpotFix, "规则", 0, "文风", deconText);
        Check("修订提示词注入拆书报告", reviserWithDecon.Contains("拆书参考") && reviserWithDecon.Contains("可复用模板"));

        state.SelectBook(book.Id);
        Check("工作台加载拆书数据", state.HasDeconstructionReport() && state.HasDeconstructionSummary() && state.DeconstructionBadgeText() == "已拆书");
        state.GoDeconstruction();
        Check("拆书独立功能页", state.IsDeconstructTab() && state.DeconstructMenuClass().Contains("is-selected") && state.ActiveTab.Value == "deconstruct" && !state.IsStyleTab());
        Check("拆书面板渲染", state.DeconstructionReportDisplayText().Contains("可复用模板") && state.DeconstructionSummaryLine1().Contains("参考书目") && state.DeconstructSampleHintText().Contains("共 2 章"));
        Check("资料库包含拆书报告", state.LoreDocTabs().Count == 6 && state.LoreDocTabs().Any(t => t.Title == "拆书报告" && t.File == "deconstruction.md"));
        state.SelectLoreDoc(5);
        Check("资料库展示拆书报告", state.LoreDocTitle() == "拆书报告" && state.LoreDocFile() == "deconstruction.md" && state.LoreDocContent().Contains("可复用模板"));
        state.FillRecentDeconstructChapters();
        Check("拆书填入最近章节", state.DeconstructChaptersInput.Value == "1, 2", state.DeconstructChaptersInput.Value);
        state.GoDeconstruction();
        state.DeconstructChaptersInput.Value = "1-2";
        state.DeconstructReferenceTitleInput.Value = "";
        state.DeconstructReferenceTextInput.Value = "";
        state.DeconstructFocusInput.Value = "人物";
        state.StartDeconstruction();
        for (int i = 0; i < 200 && (state.Busy.Value || state.DeconstructionActive.Value); i++) await Task.Delay(20);
        Check("工作台拆书完成", !state.DeconstructionActive.Value && !state.Busy.Value && state.DeconstructionReportText.Value.Contains("# 拆书报告"));
        Check("工作台拆书摘要同步", state.DeconstructionSummary.Value is not null && state.DeconstructionSummary.Value!.SourceChapters.Count == 2 && state.DeconstructionStatusText().Contains("拆书完成"));
        Check("拆书面板提示", state.DeconstructPaneHint().Contains("拆书报告") && state.DeconstructButtonText().Length > 0);
    }

    static void TestLoreEditing(IServiceProvider provider, BookWorkspaceStore store)
    {
        Console.WriteLine("[资料库文档编辑]");
        var state = provider.GetRequiredService<StudioState>();
        var book = store.CreateBook(new Book { Title = "资料库编辑测试", Genre = "xuanhuan", Premise = "测试" });
        state.SelectBook(book.Id);
        state.GoWorkspace();
        state.SwitchLorePane();
        state.SelectLoreDoc(1);
        Check("资料库默认只读", !state.LoreEditing.Value && state.LoreDocTitle() == "世界观设定");
        state.BeginLoreEdit();
        Check("开始编辑资料库文档", state.LoreEditing.Value && state.LoreEditContent.Value == store.ReadDoc(book.Id, "world_setting.md"));
        state.LoreEditContent.Value = "# 世界观设定\n\n这是一个可编辑的新设定。";
        state.SaveLoreEdit();
        Check("保存资料库文档", !state.LoreEditing.Value && store.ReadDoc(book.Id, "world_setting.md").Contains("可编辑的新设定")
            && state.LoreEditNoticeText().Contains("已保存") && state.LoreDocContent().Contains("可编辑的新设定"));

        state.BeginLoreEdit();
        state.LoreEditContent.Value = "# 世界观设定\n\n取消的修改";
        state.CancelLoreEdit();
        Check("取消编辑不写入", !state.LoreEditing.Value && !store.ReadDoc(book.Id, "world_setting.md").Contains("取消的修改"));

        state.SelectLoreDoc(2);
        state.BeginLoreEdit();
        state.LoreEditContent.Value = "# 人物设定\n\n自动保存的人物设定";
        state.SelectLoreDoc(3);
        Check("切换文档自动保存", !state.LoreEditing.Value && state.LoreDocIndex.Value == 3
            && store.ReadDoc(book.Id, "characters.md").Contains("自动保存的人物设定") && state.LoreEditNoticeText().Contains("自动保存"));
        Check("切换文档后编辑内容不串", !store.ReadDoc(book.Id, "book_rules.md").Contains("自动保存的人物设定"));

        state.SelectLoreDoc(4);
        state.BeginLoreEdit();
        state.LoreEditContent.Value = "# 文风指南\n\n冷峻克制的新文风";
        state.SaveLoreEdit();
        Check("编辑文风指南同步作品", store.ReadStyleGuide(book.Id).Contains("冷峻克制的新文风")
            && store.LoadBook(book.Id)!.StyleGuide.Contains("冷峻克制的新文风"));

        state.SelectLoreDoc(5);
        state.BeginLoreEdit();
        state.LoreEditContent.Value = "# 拆书报告\n\n## 一、作品概览\n可编辑拆书内容";
        state.SaveLoreEdit();
        Check("编辑拆书报告同步状态", !state.LoreEditing.Value && state.HasDeconstructionReport()
            && state.DeconstructionReportText.Value.Contains("可编辑拆书内容") && store.ReadDeconstruction(book.Id).Contains("可编辑拆书内容"));

        state.SelectLoreDoc(0);
        state.BeginLoreEdit();
        state.LoreEditContent.Value = "# 大纲\n\n离开资料库自动保存的大纲";
        state.SwitchTextPane();
        Check("离开资料库自动保存", state.IsTextPane() && !state.LoreEditing.Value && store.ReadOutline(book.Id).Contains("离开资料库自动保存的大纲"));
    }

    static async Task TestWebBookExplore(IServiceProvider provider, BookWorkspaceStore store)
    {
        Console.WriteLine("[网络书籍探索]");
        const string searchHtml = """
        <ul>
        <li class="booklink"><a class="link" href="/ebooks/98"><span class="cell content"><span class="title">A Tale of Two Cities</span><span class="subtitle">Charles Dickens</span><span class="extra">48666 downloads</span></span></a></li>
        <li class="booklink"><a class="link" href="/ebooks/1342"><span class="cell content"><span class="title">Pride &amp; Prejudice</span><span class="subtitle">Jane Austen</span><span class="extra">42 downloads</span></span></a></li>
        </ul>
        """;
        var parsed = WebBookExploreService.ParseSearchHtml(searchHtml, 10);
        Check("网络书籍解析搜索结果", parsed.Count == 2 && parsed[0].Id == "98" && parsed[0].Title == "A Tale of Two Cities"
            && parsed[0].Author == "Charles Dickens" && parsed[1].Title == "Pride & Prejudice" && parsed[1].MetaText.Contains("Jane Austen"));

        const string raw = "The Project Gutenberg eBook of Test\n\nTitle: Test Book\nAuthor: Jane Doe\nLanguage: English\n\n*** START OF THE PROJECT GUTENBERG EBOOK TEST BOOK ***\n\nChapter 1\n\nIt was a bright cold day in April, and the clocks were striking thirteen.\n\n\n\nSecond paragraph, followed by a longer paragraph so that truncation can preserve a paragraph boundary cleanly.\n*** END OF THE PROJECT GUTENBERG EBOOK TEST BOOK ***\nLicense footer";
        var excerpt = WebBookExploreService.ExtractExcerpt("123", raw, 5000);
        Check("网络书籍提取元数据", excerpt.Success && excerpt.Title == "Test Book" && excerpt.Author == "Jane Doe" && excerpt.Language == "English");
        Check("网络书籍剥离头尾", excerpt.Text.StartsWith("Chapter 1") && excerpt.Text.Contains("clocks were striking thirteen")
            && !excerpt.Text.Contains("Project Gutenberg") && !excerpt.Text.Contains("License footer") && excerpt.TotalChars == excerpt.Text.Length);
        var truncated = WebBookExploreService.ExtractExcerpt("123", raw, 100);
        Check("网络书籍节选截断", truncated.Success && truncated.Text.Contains("节选") && truncated.Text.Length < truncated.TotalChars
            && truncated.TotalChars == excerpt.TotalChars);
        var blank = WebBookExploreService.ExtractExcerpt("1", "   ");
        Check("网络书籍空内容处理", !blank.Success && blank.Error.Length > 0);

        string frontMatter = "Title: Front Test\n\n*** START OF THE PROJECT GUTENBERG EBOOK FRONT TEST ***\n\nCONTENTS\n\nCHAPTER I\n\nCHAPTER II\n\nPREFACE\n\nThis is only a short preface for the book.\n\nCHAPTER I\n\n" + string.Concat(Enumerable.Repeat("It was a quiet morning in the valley, and the old road wound past the river. ", 20)) + "\n\nCHAPTER II\n\nAnother chapter follows here with more prose and dialogue.";
        var front = WebBookExploreService.ExtractExcerpt("9", frontMatter, 2000);
        Check("网络书籍跳过前言从正文取样", front.Success && front.Text.StartsWith("CHAPTER I")
            && !front.Text.Contains("CONTENTS") && !front.Text.Contains("only a short preface"));

        using var http = new HttpClient(new FakeWebBookHandler(searchHtml, raw));
        var svc = new WebBookExploreService(http);
        var list = await svc.SearchAsync("dickens", 5);
        Check("网络书籍 HTTP 搜索", list.Count == 2 && list[0].Id == "98");
        var hot = await svc.SearchAsync("", 5);
        Check("网络书籍 HTTP 热门探索", hot.Count == 2);
        var fetched = await svc.FetchExcerptAsync("123", 5000);
        Check("网络书籍 HTTP 获取节选", fetched.Success && fetched.Title == "Test Book" && fetched.Text.Contains("Chapter 1"));
        var badId = await svc.FetchExcerptAsync("abc");
        Check("网络书籍拒绝非法编号", !badId.Success && badId.Error.Length > 0);

        var state = provider.GetRequiredService<StudioState>();
        var original = state.BookExplorer;
        state.BookExplorer = new FakeBookExploreService();
        try
        {
            var book = store.CreateBook(new Book { Title = "探索测试", Genre = "xuanhuan", Premise = "测试" });
            var chapterService = provider.GetRequiredService<ChapterFileService>();
            chapterService.CreateChapter(book.Id, 1, "第一章", "这是本书自己的章节正文，用于确认载入网络书籍后不会回退到默认章节取样。");
            chapterService.CreateChapter(book.Id, 2, "第二章", "第二章正文内容，确保默认最近三章有取样来源可用于验证。");
            state.SelectBook(book.Id);
            state.GoStyleTraining();
            state.StyleExplore.Query.Value = "dickens";
            state.SearchStyleWebBooks();
            for (int i = 0; i < 200 && (state.StyleExplore.Searching.Value || state.StyleExplore.Results.Value.Count == 0); i++) await Task.Delay(20);
            Check("文风训练探索结果", state.StyleExplore.Results.Value.Count == 1 && state.StyleExplore.Status.Value.Contains("找到 1 本"));
            state.LoadStyleWebBook("98");
            for (int i = 0; i < 200 && (state.StyleExplore.Loading.Value || state.StyleExplore.LoadedSource.Value.Length == 0); i++) await Task.Delay(20);
            Check("文风训练载入网络书籍", state.StyleReferenceTextInput.Value.Contains("Fake excerpt") && state.StyleSampleChaptersInput.Value == ""
                && state.StyleExplore.LoadedSource.Value.Contains("A Tale of Two Cities") && state.StyleExplore.Status.Value.Contains("开始训练"));
            state.StartStyleTraining();
            for (int i = 0; i < 200 && (state.Busy.Value || state.StyleTrainingActive.Value); i++) await Task.Delay(20);
            Check("根据网络书籍训练文风", state.StyleTraining.Value is not null && state.StyleTraining.Value!.ReferenceChars > 100
                && state.StyleTraining.Value.SampleChapters.Count == 0 && state.StyleGuideText.Value.Contains("# 文风指南"));

            state.GoDeconstruction();
            state.SearchDeconstructWebBooks();
            for (int i = 0; i < 200 && (state.DeconstructExplore.Searching.Value || state.DeconstructExplore.Results.Value.Count == 0); i++) await Task.Delay(20);
            state.LoadDeconstructWebBook("98");
            for (int i = 0; i < 200 && (state.DeconstructExplore.Loading.Value || state.DeconstructExplore.LoadedSource.Value.Length == 0); i++) await Task.Delay(20);
            Check("拆书载入网络书籍", state.DeconstructReferenceTitleInput.Value.Contains("A Tale of Two Cities")
                && state.DeconstructReferenceTitleInput.Value.Contains("Charles Dickens") && state.DeconstructChaptersInput.Value == ""
                && state.DeconstructReferenceTextInput.Value.Contains("Fake excerpt") && state.DeconstructExplore.Status.Value.Contains("开始拆书"));
            state.StartDeconstruction();
            for (int i = 0; i < 200 && (state.Busy.Value || state.DeconstructionActive.Value); i++) await Task.Delay(20);
            Check("根据网络书籍拆书", !state.DeconstructionActive.Value && state.DeconstructionReportText.Value.Contains("# 拆书报告")
                && state.DeconstructionSummary.Value is not null && state.DeconstructionSummary.Value!.ReferenceTitle.Contains("A Tale of Two Cities")
                && state.DeconstructionSummary.Value!.ReferenceChars > 100 && state.DeconstructionSummary.Value.SourceChapters.Count == 0);
        }
        finally
        {
            state.BookExplorer = original;
        }
    }

    sealed class FakeWebBookHandler : HttpMessageHandler
    {
        readonly string _searchHtml;
        readonly string _text;
        public FakeWebBookHandler(string searchHtml, string text)
        {
            _searchHtml = searchHtml;
            _text = text;
        }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri?.ToString() ?? "";
            string body = url.Contains("/ebooks/search/") ? _searchHtml : _text;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "text/plain"),
            });
        }
    }

    sealed class FakeBookExploreService : WebBookExploreService
    {
        public override Task<List<WebBookCandidate>> SearchAsync(string? query, int limit = 12, CancellationToken ct = default)
            => Task.FromResult(new List<WebBookCandidate>
            {
                new() { Id = "98", Title = "A Tale of Two Cities", Author = "Charles Dickens", Extra = "48666 downloads" },
            });

        public override Task<WebBookExcerpt> FetchExcerptAsync(string id, int maxChars = 5000, CancellationToken ct = default)
            => Task.FromResult(new WebBookExcerpt
            {
                Success = true,
                Id = id,
                Title = "A Tale of Two Cities",
                Author = "Charles Dickens",
                Language = "English",
                TotalChars = 1200,
                Text = "Fake excerpt: " + new string('风', 240),
            });
    }

    static async Task TestSelfCheck(IServiceProvider provider, BookWorkspaceStore store)
    {
        Console.WriteLine("[自检查]");
        var chapters = provider.GetRequiredService<ChapterFileService>();
        var selfCheck = provider.GetRequiredService<SelfCheckService>();
        var state = provider.GetRequiredService<StudioState>();
        var book = store.CreateBook(new Book { Title = "自检测试", Genre = "xuanhuan", Premise = "旧案与青铜信物" });
        chapters.CreateChapter(book.Id, 1, "夜探", "雨声压住了长街。林砚贴着墙根停下，听见屋里有人压低声音谈一笔旧物交易。");
        chapters.CreateChapter(book.Id, 2, "旧识", "旧识坐在灯下，替他倒了一碗冷茶。林砚把一张写着交易暗号的纸推过桌面。");
        chapters.CreateChapter(book.Id, 4, "空白", "");

        var report = await selfCheck.RunAsync(book.Id, false);
        Check("自检查解析当前作品", report.BookTitle == "自检测试" && report.BookId == book.Id);
        Check("自检查模型配置", report.Items.Any(i => i.Id == "env-model" && i.Severity != SelfCheckSeverity.Error));
        Check("自检查存储与技能", report.Items.Any(i => i.Id == "env-books-root" && i.Severity == SelfCheckSeverity.Pass)
            && report.Items.Any(i => i.Id == "env-export-dir" && i.Severity == SelfCheckSeverity.Pass)
            && report.Items.Any(i => i.Id == "env-skills" && i.Severity == SelfCheckSeverity.Pass));
        Check("自检查空章节", report.Items.Any(i => i.Id == "chapter-empty" && i.Severity == SelfCheckSeverity.Warning && i.Detail.Contains("4")));
        Check("自检查章节编号", report.Items.Any(i => i.Id == "chapter-numbers" && i.Severity == SelfCheckSeverity.Warning && i.Detail.Contains("3")));
        Check("自检查未审校章节", report.Items.Any(i => i.Id == "chapter-audit" && i.Severity == SelfCheckSeverity.Info));
        Check("自检查设定文档提示", report.Items.Any(i => i.Id == "doc-world" && i.Severity == SelfCheckSeverity.Warning)
            && report.Items.Any(i => i.Id == "doc-outline" && i.Severity == SelfCheckSeverity.Warning));
        Check("自检查文风与拆书可选", report.Items.Any(i => i.Id == "doc-style" && i.Severity == SelfCheckSeverity.Info)
            && !report.Items.Any(i => i.Id == "doc-deconstruction"));
        Check("自检查一致性通过", report.Items.Any(i => i.Id == "consistency" && i.Severity == SelfCheckSeverity.Pass));
        Check("自检查统计计数", report.PassCount > 0 && report.WarningCount > 0 && report.ErrorCount == 0 && report.NonPassCount == report.InfoCount + report.WarningCount);
        Check("自检查问题摘要", report.SummaryText.Contains("警告") && report.SummaryText.Contains("提示"));

        var emptyBook = store.CreateBook(new Book { Title = "空书自检", Genre = "xianxia", Premise = "尚未开篇" });
        var emptyReport = await selfCheck.RunAsync(emptyBook.Id, false);
        Check("自检查空作品仍检查设定", emptyReport.Items.Any(i => i.Id == "book-progress" && i.Severity == SelfCheckSeverity.Warning)
            && emptyReport.Items.Any(i => i.Id == "doc-world" && i.Severity == SelfCheckSeverity.Warning)
            && emptyReport.Items.Any(i => i.Id == "consistency" && i.Severity == SelfCheckSeverity.Pass));

        var deep = await selfCheck.RunAsync(book.Id, true);
        Check("自检查模型连通性", deep.ConnectivityTested && deep.Items.Any(i => i.Id == "env-llm-connect" && i.Severity == SelfCheckSeverity.Pass));
        string chatReport = SelfCheckService.FormatChatReport(report);
        Check("自检查文本摘要", chatReport.Contains("自检查完成") && chatReport.Contains("《自检测试》") && chatReport.Contains("章节编号不连续"));

        state.SelectBook(book.Id);
        state.GoSelfCheck();
        for (int i = 0; i < 300 && (state.SelfCheckRunning.Value || !state.HasSelfCheckReport()); i++) await Task.Delay(20);
        Check("工作台进入自检查页", state.IsSelfCheckTab() && state.SelfCheckMenuClass().Contains("is-selected") && !state.Busy.Value);
        Check("自检查报告同步到视图", state.HasSelfCheckReport() && state.SelfCheckWarningCount() > 0 && state.SelfCheckErrorCount() == 0);
        var categories = state.SelfCheckCategories();
        Check("自检查分类顺序", categories.Count == 3 && categories[0] == "作品与章节" && categories[1] == "设定与记忆" && categories[2] == "应用环境");
        Check("自检查视图状态与摘要", state.SelfCheckStatusText().Contains("警告") && state.SelfCheckStatusClass().Contains("is-warn")
            && state.SelfCheckContextText().Contains("《自检测试》") && state.SelfCheckButtonText() == "重新自检");
        Check("自检查条目样式与定位", state.SelfCheckItems("作品与章节").Any(i => i.Id == "chapter-empty" && state.SelfCheckItemClass(i).Contains("is-warn") && state.SelfCheckSeverityClass(i).Contains("is-warn"))
            && state.SelfCheckItems("设定与记忆").Count > 0 && state.SelfCheckItems("应用环境").Count > 0);
        int totalVisible = state.SelfCheckVisibleCount();
        state.ToggleSelfCheckHidePass();
        Check("自检查隐藏通过项", state.SelfCheckHidePass.Value && state.SelfCheckVisibleCount() < totalVisible
            && state.SelfCheckItems("作品与章节").All(i => i.Severity != SelfCheckSeverity.Pass)
            && state.SelfCheckHidePassText() == "显示全部");
        state.ToggleSelfCheckHidePass();

        int beforeChat = state.Chat.Value.Count;
        state.SelfCheckDeepCheck.Value = true;
        state.RunSelfCheckCommand();
        for (int i = 0; i < 300 && (state.SelfCheckRunning.Value || state.Chat.Value.Count == beforeChat); i++) await Task.Delay(20);
        Check("自检查会话指令输出", state.Chat.Value.Skip(beforeChat).Any(m => m.IsAssistant && m.Text.Contains("自检查完成") && m.Text.Contains("《自检测试》")));
        Check("自检查连通性写入报告", state.SelfCheckReport.Value?.ConnectivityTested == true
            && state.SelfCheckContextText().Contains("已检测模型连通性"));
        state.OpenSelfCheckItem(new SelfCheckItem { ChapterNumber = 1 });
        Check("自检查定位章节", state.ActiveTab.Value == "workspace" && state.IsTextPane() && state.SelectedChapterNumber.Value == 1);
    }

    static void TestLlm(LlmService llm)
    {
        Console.WriteLine("[LlmService]");
        Check("Mock 提供方", llm.Config.IsMock);
        string text = llm.CompleteAsync("你是一个写手", "写一段话", null, null, "writer").GetAwaiter().GetResult();
        Check("文本补全", !string.IsNullOrWhiteSpace(text));

        var audit = llm.CompleteJsonAsync<AuditResult>("你是审校官", "审校", 0.0, "auditor").GetAwaiter().GetResult();
        Check("JSON 补全", audit is not null && audit!.Score > 0, $"得分 {audit?.Score}");

        var deltas = new List<string>();
        string streamed = llm.CompleteAsync("你是一个写手", "写一段话", null, null, "writer", default, d => deltas.Add(d)).GetAwaiter().GetResult();
        Check("流式补全分片", deltas.Count > 1, $"分片数 {deltas.Count}");
        Check("流式补全拼接一致", string.Concat(deltas) == streamed);
    }

    static void TestLlmFeatures(LlmService llm)
    {
        Console.WriteLine("[Pi.NET 高级能力]");

        var book = new Book { Title = "预算测试", Genre = "xuanhuan", Premise = "复仇", TargetChapterCount = 100, WordsPerChapter = 3000 };
        var genre = GenreLibrary.Get("xuanhuan");
        string longOutline = new string('大', 20000);
        string legacy = PromptTemplates.WriterPrompt(book, genre, longOutline, "记忆", "文风", "规则", 1, "第一章", null, null);
        string budgeted = PromptTemplates.WriterPrompt(book, genre, longOutline, "记忆", "文风", "规则", 1, "第一章", null, null, 8000);
        Check("提示词预算截断", budgeted.Contains("已截断") && budgeted.Length < legacy.Length, $"legacy={legacy.Length} budgeted={budgeted.Length}");
        Check("审校提示词预算截断", PromptTemplates.AuditorPrompt(book, genre, 1, new string('文', 20000), "记忆", "规则", 6000).Contains("已截断"));

        Check("内置模型目录", ModelCatalog.Providers.Count >= 10, $"实际 {ModelCatalog.Providers.Count}");
        var openai = ModelCatalog.FindProvider("openai");
        Check("目录提供方查询", openai is not null && openai!.Models.Count > 0);
        var spec = ModelCatalog.ResolveSpec(new LlmConfig { Provider = LlmProvider.OpenAiCompatible, BaseUrl = "https://api.deepseek.com/v1", Model = "deepseek-chat", CatalogProvider = "deepseek" });
        Check("模型解析上下文窗口", spec.ContextWindow > 0 && spec.BaseUrl.Length > 0, $"window={spec.ContextWindow}");

        var schema = StructuredOutput.ToSchemaDictionary(StructuredOutput.AuditSchema);
        Check("结构化输出 Schema 转换", schema.ContainsKey("type") && schema.ContainsKey("properties"));
        var choice = StructuredOutput.BuildToolChoice("anthropic-messages", "submit_audit");
        Check("工具强制选择", choice is not null && choice.ToJsonString().Contains("submit_audit"));

        var usage = new LlmUsage { Input = 10, Output = 20, TotalTokens = 30, Cost = 0.01 };
        usage.Add(new LlmUsage { Input = 5, Output = 5, TotalTokens = 10, Cost = 0.02 });
        Check("用量累加", usage.Input == 15 && usage.TotalTokens == 40 && Math.Abs(usage.Cost - 0.03) < 1e-9);
        Check("用量摘要", usage.ShortText().Contains("输入 15") && usage.TotalText().Contains("40 tokens"));

        Check("Mock 模式配图返回说明", llm.ResolveImageSpec(llm.Config) is null && llm.GenerateImageAsync("测试").GetAwaiter().GetResult().Error!.Length > 0);
        Check("图片生成模型目录可用", ImageModels.GetImageProviders().Count > 0);
    }

    static async Task<Pi.Ai.Types.AssistantMessage> CollectDone(Pi.Ai.Types.IAssistantMessageEventStream stream)
    {
        Pi.Ai.Types.AssistantMessage? msg = null;
        await foreach (var evt in stream)
            if (evt is Pi.Ai.Types.AssistantMessageEvent.Done done) msg = done.Message;
        return msg!;
    }

    static async Task TestFauxAndDeferred()
    {
        Console.WriteLine("[Faux 脚本化与延迟响应]");
        var faux = Pi.Ai.Providers.Faux.CreateProvider(new Pi.Ai.Providers.Faux.FauxProviderOptions
        {
            Deferred = new Pi.Ai.Providers.Faux.FauxDeferredOptions { PendingFetches = 1, PollAfterMs = 1 },
        });
        var model = faux.Models[0];
        var models = new Pi.Ai.Models.Models();
        models.SetProvider(faux.Provider);
        var ctx = new List<Pi.Ai.Types.ChatMessage> { Pi.Ai.Types.Messages.UserText("你好") };
        var dict = new Dictionary<string, object?>
        {
            ["apiKey"] = "unused",
            ["baseUrl"] = model.BaseUrl,
            ["maxTokens"] = 256,
            ["temperature"] = 0.0,
        };

        faux.SetResponses(new Pi.Ai.Providers.Faux.FauxResponseStep[] { Pi.Ai.Providers.Faux.Response.Text("脚本化回答") });
        var plain = await CollectDone(models.StreamSimple(model, ctx, dict));
        string plainText = string.Concat(plain.Content.OfType<Pi.Ai.Types.TextContent>().Select(x => x.Text));
        Check("Faux 脚本化响应", plain.StopReason == Pi.Ai.Types.StopReason.Stop && plainText == "脚本化回答", plainText);

        faux.SetResponses(new Pi.Ai.Providers.Faux.FauxResponseStep[] { Pi.Ai.Providers.Faux.Response.Text("延迟完成") });
        var deferredDict = new Dictionary<string, object?>(dict) { ["deferred"] = true };
        var final = await CollectDone(models.StreamSimple(model, ctx, deferredDict));
        Check("Faux 延迟首响应返回句柄", final.StopReason == Pi.Ai.Types.StopReason.Deferred && final.Deferred is not null);
        int fetches = 0;
        while (final.StopReason == Pi.Ai.Types.StopReason.Deferred && final.Deferred is not null && fetches < 5)
        {
            fetches++;
            final = await CollectDone(models.StreamDeferred(model, final.Deferred, deferredDict));
        }
        string deferredText = string.Concat(final.Content.OfType<Pi.Ai.Types.TextContent>().Select(x => x.Text));
        Check("Faux 延迟轮询取回结果", deferredText == "延迟完成" && fetches == 2, $"fetches={fetches} text={deferredText}");
        Check("Faux 延迟取回计数", faux.State.DeferredFetchCount == 2, $"count={faux.State.DeferredFetchCount}");

        bool toolRan = false;
        var schema = new Pi.Ai.Types.ToolSchema(StructuredOutput.ToSchemaDictionary(new System.Text.Json.Nodes.JsonObject
        {
            ["type"] = "object",
            ["properties"] = new System.Text.Json.Nodes.JsonObject
            {
                ["msg"] = new System.Text.Json.Nodes.JsonObject { ["type"] = "string" },
            },
        }));
        var echo = new Pi.Agent.Types.AgentTool("echo_tool", "回显", schema, "回显", (callId, args, ct, update) =>
        {
            toolRan = true;
            return Task.FromResult(new Pi.Agent.Types.AgentToolResult(new Pi.Ai.Types.ContentBlock[]
            {
                new Pi.Ai.Types.TextContent("pong"),
            }));
        });
        var script = Pi.Ai.Providers.Faux.CreateStreamFn(new Pi.Ai.Providers.Faux.FauxResponseStep[]
        {
            Pi.Ai.Providers.Faux.Response.ToolUse(new Pi.Ai.Types.ToolCallContent("call-1", "echo_tool", new System.Text.Json.Nodes.JsonObject { ["msg"] = "ping" })),
            Pi.Ai.Providers.Faux.Response.Text("工具完成"),
        });
        var agent = new Pi.Agent.Agent(new Pi.Agent.AgentOptions
        {
            SystemPrompt = "测试",
            Model = new Pi.Ai.Types.Model(model.Id, model.Name, model.Api, model.Provider, null),
            Tools = new List<Pi.Agent.Types.AgentTool> { echo },
            StreamFn = script,
            ToolExecution = Pi.Agent.Types.ToolExecutionMode.Sequential,
        });
        var agentText = new StringBuilder();
        using (agent.Subscribe((ev, token) =>
        {
            if (ev is Pi.Agent.Types.AgentEvent.MessageUpdate mu && mu.AssistantMessageEvent is Pi.Ai.Types.AssistantMessageEvent.TextDelta td)
                agentText.Append(td.Delta);
            return Task.CompletedTask;
        }))
        {
            await agent.Prompt(Pi.Ai.Types.Messages.UserText("执行工具"));
        }
        Check("Faux 驱动 Agent 工具循环", toolRan && agentText.ToString().Contains("工具完成"), $"toolRan={toolRan} text={agentText}");

        var cancelFaux = Pi.Ai.Providers.Faux.CreateProvider(new Pi.Ai.Providers.Faux.FauxProviderOptions
        {
            Deferred = new Pi.Ai.Providers.Faux.FauxDeferredOptions { PendingFetches = 3, PollAfterMs = 1 },
        });
        cancelFaux.SetResponses(new Pi.Ai.Providers.Faux.FauxResponseStep[] { Pi.Ai.Providers.Faux.Response.Text("不应取回") });
        var cancelModels = new Pi.Ai.Models.Models();
        cancelModels.SetProvider(cancelFaux.Provider);
        var cancelFirst = await CollectDone(cancelModels.StreamSimple(cancelFaux.Models[0], ctx, deferredDict));
        bool cancelOk = false;
        if (cancelFirst.Deferred is not null)
        {
            await cancelFaux.Provider.CancelDeferredAsync(cancelFaux.Models[0], cancelFirst.Deferred, deferredDict, default);
            cancelOk = cancelFaux.State.CancelledDeferred.Count == 1;
        }
        Check("Faux 延迟取消", cancelOk, $"cancelled={cancelFaux.State.CancelledDeferred.Count}");
    }
    static async Task TestMcp(string root)
    {
        Console.WriteLine("[MCP 外部工具]");
        var cfgStore = new AppConfigStore(Path.Combine(root, "mcp-config.json"));
        cfgStore.Update(c =>
        {
            c.McpServers.Add(new McpServerConfig { Name = "demo", Transport = "stdio", Command = "unused" });
        });
        var mcp = new McpToolService(cfgStore);
        Check("MCP 启用服务识别", mcp.HasEnabledServers);

        var (clientTransport, serverTransport) = Pi.Mcp.Transports.InMemoryTransportPair.Create();
        await serverTransport.StartAsync();
        using var sub = serverTransport.OnMessage(async msg =>
        {
            if (msg is Pi.Mcp.Protocol.JsonRpcMessage.Request req)
            {
                System.Text.Json.Nodes.JsonNode? result = req.Method switch
                {
                    "initialize" => new System.Text.Json.Nodes.JsonObject
                    {
                        ["protocolVersion"] = "2025-11-25",
                        ["capabilities"] = new System.Text.Json.Nodes.JsonObject { ["tools"] = new System.Text.Json.Nodes.JsonObject() },
                        ["serverInfo"] = new System.Text.Json.Nodes.JsonObject { ["name"] = "demo", ["version"] = "1.0" },
                    },
                    "tools/list" => new System.Text.Json.Nodes.JsonObject
                    {
                        ["tools"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
                        {
                            ["name"] = "echo_text",
                            ["description"] = "回显文本",
                            ["inputSchema"] = new System.Text.Json.Nodes.JsonObject
                            {
                                ["type"] = "object",
                                ["properties"] = new System.Text.Json.Nodes.JsonObject
                                {
                                    ["text"] = new System.Text.Json.Nodes.JsonObject { ["type"] = "string" },
                                },
                                ["required"] = new System.Text.Json.Nodes.JsonArray("text"),
                            },
                        }),
                    },
                    "tools/call" => new System.Text.Json.Nodes.JsonObject
                    {
                        ["content"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
                        {
                            ["type"] = "text",
                            ["text"] = "MCP 回显：" + ((((req.Params as System.Text.Json.Nodes.JsonObject)?["arguments"] as System.Text.Json.Nodes.JsonObject)?["text"]?.GetValue<string>()) ?? ""),
                        }),
                        ["isError"] = false,
                    },
                    _ => new System.Text.Json.Nodes.JsonObject(),
                };
                await serverTransport.SendAsync(new Pi.Mcp.Protocol.JsonRpcMessage.SuccessResponse(req.Id, result));
            }
        });
        mcp.TransportFactory = _ => clientTransport;

        var tools = await mcp.ListToolsAsync();
        Check("MCP 工具发现", tools.Count == 1 && tools[0].QualifiedName == "mcp__demo__echo_text", $"count={tools.Count}");
        var agentTools = await mcp.BuildAgentToolsAsync();
        Check("MCP 工具注入 Agent", agentTools.Count == 1 && agentTools[0].Name == "mcp__demo__echo_text", $"count={agentTools.Count}");
        string echo = await mcp.CallAsync("mcp__demo__echo_text", new System.Text.Json.Nodes.JsonObject { ["text"] = "你好" });
        Check("MCP 工具调用与文本提取", echo == "MCP 回显：你好", echo);
        await mcp.CloseAllAsync();
        Check("MCP 诊断记录", mcp.Diagnostics.Any(d => d.Contains("demo 已连接")));
    }
    static async Task TestLlmStreaming(string root)
    {
        Console.WriteLine("[LlmService 流式 HTTP]");
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var server = Task.Run(async () =>
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII);
                while (true)
                {
                    string? line = await reader.ReadLineAsync();
                    if (string.IsNullOrEmpty(line)) break;
                }
                string sse =
                    "data: {\"id\":\"chatcmpl-test\",\"object\":\"chat.completion.chunk\",\"model\":\"test-model\",\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":\"夜色\"},\"finish_reason\":null}]}\n\n" +
                    "data: {\"id\":\"chatcmpl-test\",\"object\":\"chat.completion.chunk\",\"model\":\"test-model\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"压下来\"},\"finish_reason\":null}]}\n\n" +
                    "data: {\"id\":\"chatcmpl-test\",\"object\":\"chat.completion.chunk\",\"model\":\"test-model\",\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}]}\n\n" +
                    "data: [DONE]\n\n";
                byte[] payload = Encoding.UTF8.GetBytes(sse);
                byte[] header = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nContent-Length: " + payload.Length + "\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(header, 0, header.Length);
                await stream.WriteAsync(payload, 0, payload.Length);
                await stream.FlushAsync();
            }
            catch { /* 测试服务器异常不影响断言 */ }
        });

        var config = new AppConfigStore(Path.Combine(root, "stream-config.json"));
        config.Config.Llm.Provider = LlmProvider.OpenAiCompatible;
        config.Config.Llm.ApiKey = "test-key";
        config.Config.Llm.BaseUrl = $"http://127.0.0.1:{port}/v1";
        config.Config.Llm.Model = "test-model";
        var llm = new LlmService(config);

        var deltas = new List<string>();
        string text = await llm.CompleteAsync("系统", "用户", null, null, "writer", default, d => deltas.Add(d));
        await server;
        listener.Stop();

        Check("HTTP 流式解析", text == "夜色压下来", "实际 " + text);
        Check("HTTP 流式增量回调", deltas.Count == 2 && deltas[0] == "夜色" && deltas[1] == "压下来", $"分片 {deltas.Count}");
    }

    static async Task TestLlmAnthropicStreaming(string root)
    {
        Console.WriteLine("[LlmService Anthropic 流式 HTTP]");
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string requestLine = "";

        var server = Task.Run(async () =>
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII);
                requestLine = await reader.ReadLineAsync() ?? "";
                while (true)
                {
                    string? line = await reader.ReadLineAsync();
                    if (string.IsNullOrEmpty(line)) break;
                }
                string sse =
                    "event: message_start\ndata: {\"type\":\"message_start\",\"message\":{\"id\":\"msg_test\",\"model\":\"claude-test\",\"usage\":{\"input_tokens\":5,\"output_tokens\":1}}}\n\n" +
                    "event: content_block_start\ndata: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"text\",\"text\":\"\"}}\n\n" +
                    "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"夜色\"}}\n\n" +
                    "event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"压下来\"}}\n\n" +
                    "event: content_block_stop\ndata: {\"type\":\"content_block_stop\",\"index\":0}\n\n" +
                    "event: message_delta\ndata: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\"},\"usage\":{\"output_tokens\":3}}\n\n" +
                    "event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n";
                byte[] payload = Encoding.UTF8.GetBytes(sse);
                byte[] header = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nContent-Length: " + payload.Length + "\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(header, 0, header.Length);
                await stream.WriteAsync(payload, 0, payload.Length);
                await stream.FlushAsync();
            }
            catch { /* 测试服务器异常不影响断言 */ }
        });

        var config = new AppConfigStore(Path.Combine(root, "anthropic-config.json"));
        config.Config.Llm.Provider = LlmProvider.Anthropic;
        config.Config.Llm.ApiKey = "test-key";
        config.Config.Llm.BaseUrl = $"http://127.0.0.1:{port}/v1";
        config.Config.Llm.Model = "claude-test";
        var llm = new LlmService(config);

        var deltas = new List<string>();
        string text = await llm.CompleteAsync("系统", "用户", null, null, "writer", default, d => deltas.Add(d));
        await server;
        listener.Stop();

        Check("Anthropic 接口路径规范化", requestLine.Contains("POST /v1/messages "), "请求行 " + requestLine);
        Check("Anthropic 流式解析", text == "夜色压下来", "实际 " + text);
        Check("Anthropic 流式增量回调", deltas.Count == 2 && deltas[0] == "夜色" && deltas[1] == "压下来", $"分片 {deltas.Count}");
    }

    static void TestProfiles(string root)
    {
        Console.WriteLine("[多模型 API 配置]");
        string path = Path.Combine(root, "profiles-config.json");
        JsonUtil.WriteFile(path, new AppConfig
        {
            Llm = new LlmConfig
            {
                Provider = LlmProvider.OpenAiCompatible,
                BaseUrl = "https://api.deepseek.com/v1",
                ApiKey = "sk-legacy",
                Model = "deepseek-chat",
            },
        });

        var store = new AppConfigStore(path);
        Check("旧配置迁移为档案",
            store.Config.Profiles.Count == 1
            && store.Config.Profiles[0].ApiKey == "sk-legacy"
            && store.Config.ActiveProfileId == store.Config.Profiles[0].Id);
        Check("迁移后推断名称", store.Config.Profiles[0].Name == "DeepSeek", store.Config.Profiles[0].Name);

        store.Config.Profiles.Add(new LlmConfig
        {
            Id = "llm_second",
            Name = "本地 Ollama",
            BaseUrl = "http://127.0.0.1:11434/v1",
            Model = "qwen2.5:14b",
        });
        store.Save();

        var reloaded = new AppConfigStore(path);
        Check("多档案持久化", reloaded.Config.Profiles.Count == 2);
        var llm = new LlmService(reloaded);
        Check("默认仍为原档案", llm.Config.Model == "deepseek-chat");

        reloaded.ActivateProfile("llm_second");
        Check("切换生效档案", llm.Config.Model == "qwen2.5:14b" && reloaded.Config.Llm.Id == "llm_second");
        Check("本地接口无需 Key 不降级 Mock", !llm.Config.IsMock);

        reloaded.Config.Profiles.Add(new LlmConfig
        {
            Id = "llm_third",
            Name = "远程无 Key",
            BaseUrl = "https://api.openai.com/v1",
            Model = "gpt-4o-mini",
        });
        reloaded.ActivateProfile("llm_third");
        Check("远程接口无 Key 降级 Mock", llm.Config.IsMock);

        string reply = llm.TestProfileAsync(new LlmConfig { Id = "llm_mock", Name = "Mock", Provider = LlmProvider.Mock }).GetAwaiter().GetResult();
        Check("测试连接（Mock）", !string.IsNullOrWhiteSpace(reply));
    }

    static string LlmMockCharactersSample() =>
        "# 人物设定\n\n## 林砚（主角）\n" +
        "- 核心性格特质：冷静、隐忍、重情义\n" +
        "- 说话方式：语气平淡克制；节奏偏慢；用词精准简短；句式多为短句；口头禅「急什么」；示例台词：「天亮之前，账总要算的。」\n" +
        "- 行为模式：先观察后动手；不轻易承诺，承诺必守\n" +
        "- 成长弧线方向：从独自承担走向学会信任他人\n";

    static void TestMemory(MemoryStore memory, BookWorkspaceStore store)
    {
        Console.WriteLine("[MemoryStore]");
        var book = store.CreateBook(new Book { Title = "记忆测试" });
        Check("空记忆上下文", memory.BuildContext(book.Id).Contains("暂无"));

        memory.ApplyExtraction(book.Id, 1, "第一章", new MemoryExtractionResult
        {
            Summary = new ExtractSummary { Summary = "摘要", KeyEvents = { "事件" }, EndingHook = "钩子" },
            CharacterStates = { new ExtractState { CharacterName = "张三", Location = "城中" } },
            Memories = { new ExtractMemory { Type = "plot", Title = "关键记忆", Content = "内容", Importance = "high" } },
            Foreshadowing = { new ExtractForeshadowing { Title = "铜牌", Description = "未明", Action = "plant" } },
            Subplots = { new ExtractSubplot { Title = "支线", Line = "B", Action = "advance" } },
            Timeline = { new ExtractTimeline { Time = "第一夜", Title = "进城", Location = "城门" } },
        });

        var bundle = memory.Load(book.Id);
        Check("记忆写入", bundle.Summaries.Count == 1 && bundle.Memories.Count == 1 && bundle.Foreshadowing.Count == 1 && bundle.Timeline.Count == 1);
        Check("上下文生成", memory.BuildContext(book.Id).Contains("张三") && memory.BuildContext(book.Id).Contains("铜牌"));

        var issues = memory.CheckConsistency(book.Id);
        Check("一致性检查（未设定人物）", issues.Exists(i => i.Type == "未设定人物"));

        Console.WriteLine("[人物自生长]");
        var growthBook = store.CreateBook(new Book { Title = "成长测试" });
        var growthExtraction = new MemoryExtractionResult
        {
            Summary = new ExtractSummary { Summary = "第一章摘要" },
            CharacterGrowth =
            {
                new ExtractCharacterGrowth
                {
                    CharacterName = "沈青",
                    Type = "personality",
                    Before = "沉默寡言、独来独往",
                    After = "多疑、谨慎、开始留意同伴",
                    Evidence = "在渡口反复确认同行者来路",
                    Trigger = "被人出卖过一次",
                    Importance = 4,
                },
                new ExtractCharacterGrowth
                {
                    CharacterName = "沈青",
                    Type = "speech",
                    Before = "话少，只用短句",
                    After = "语速变快，习惯用反问压人",
                    Evidence = "连续三次反问对方",
                    Trigger = "情绪失控",
                },
                new ExtractCharacterGrowth
                {
                    CharacterName = "沈青",
                    Type = "behavior",
                    Before = "独自行动",
                    After = "行动前先确认退路",
                    Evidence = "进巷前先看了两遍巷口",
                    Trigger = "被堵过一次",
                },
            },
        };
        memory.ApplyExtraction(growthBook.Id, 1, "第一章", growthExtraction);
        var growthBundle = memory.Load(growthBook.Id);
        Check("成长记录落库", growthBundle.CharacterGrowth.Count == 3, $"实际 {growthBundle.CharacterGrowth.Count}");
        var shen = growthBundle.Characters.Find(p => p.Name == "沈青");
        Check("成长同步人物性格", shen is not null && shen!.Personality.Contains("多疑") && shen.Traits.Contains("多疑"), shen?.Personality ?? "");
        Check("成长同步说话方式", shen is not null && shen!.SpeechStyle.Contains("反问") && shen.Voice.Tone.Contains("反问"), shen?.SpeechStyle ?? "");
        Check("成长同步行为模式", shen is not null && shen!.BehaviorPatterns.Contains("行动前先确认退路"));
        Check("成长记录含触发与依据", growthBundle.CharacterGrowth.Exists(g => g.Trigger == "被人出卖过一次" && g.Evidence.Length > 0));
        var growthContext = memory.BuildContext(growthBook.Id);
        Check("上下文含人物性格区块", growthContext.Contains("人物性格与行为") && growthContext.Contains("说话方式="));
        Check("上下文含成长轨迹", growthContext.Contains("人物成长轨迹") && growthContext.Contains("沈青"));
        memory.ApplyExtraction(growthBook.Id, 1, "第一章", growthExtraction);
        Check("成长记录去重", memory.Load(growthBook.Id).CharacterGrowth.Count == 3, $"实际 {memory.Load(growthBook.Id).CharacterGrowth.Count}");
        var growthIssues = memory.CheckConsistency(growthBook.Id);
        Check("成长有依据不报错", !growthIssues.Exists(i => i.Type == "人物成长缺少依据"));
        memory.ApplyExtraction(growthBook.Id, 2, "第二章", new MemoryExtractionResult
        {
            CharacterGrowth = { new ExtractCharacterGrowth { CharacterName = "沈青", Type = "worldview", After = "不再相信任何人" } },
        });
        Check("成长缺少依据被检出", memory.CheckConsistency(growthBook.Id).Exists(i => i.Type == "人物成长缺少依据"));
    }

    static void TestTools(BookWorkspaceStore store, ChapterFileService chapters, MemoryStore memory, string root)
    {
        Console.WriteLine("[全书搜索]");
        var book = store.CreateBook(new Book { Title = "搜索测试", Genre = "xuanhuan", Premise = "寻找失落王城" });
        chapters.CreateChapter(book.Id, 1, "启程", "林砚在渡口听见有人提到青铜钥匙。");
        chapters.CreateChapter(book.Id, 2, "夜行", "夜色压下来，山道空无一人。");
        store.SaveOutline(book.Id, "# 大纲\n\n主角将前往青铜王城。");
        memory.ApplyExtraction(book.Id, 1, "启程", new MemoryExtractionResult
        {
            Memories = { new ExtractMemory { Type = "plot", Title = "青铜线索", Content = "青铜钥匙来自王城", Importance = "high" } },
        });

        var search = new BookSearchService(store, chapters, memory);
        var hits = search.Search(book.Id, "青铜");
        Check("搜索命中章节", hits.Exists(h => h.Kind == SearchHitKind.Chapter && h.ChapterNumber == 1));
        Check("搜索命中设定文档", hits.Exists(h => h.Kind == SearchHitKind.Doc && h.DocIndex == 0));
        Check("搜索命中长篇记忆", hits.Exists(h => h.Kind == SearchHitKind.Memory));
        Check("搜索无结果", search.Search(book.Id, "不存在的词").Count == 0);
        Check("搜索空关键词", search.Search(book.Id, "  ").Count == 0);
        Check("搜索片段包含关键词", hits.Find(h => h.Kind == SearchHitKind.Chapter)?.Snippet.Contains("青铜") == true);

        Console.WriteLine("[导出]");
        string mdPath = Path.Combine(root, "export-test.md");
        string txtPath = Path.Combine(root, "export-test.txt");
        chapters.ExportBookAs(book.Id, mdPath, "md");
        chapters.ExportBookAs(book.Id, txtPath, "txt");
        string md = File.ReadAllText(mdPath);
        string txt = File.ReadAllText(txtPath);
        Check("导出 Markdown", md.Contains("# 搜索测试") && md.Contains("## 第1章 启程") && md.Contains("青铜钥匙"));
        Check("导出 TXT", txt.Contains("第2章 夜行") && txt.Contains("夜色压下来") && !txt.Contains("## 第1章"));
        Check("导出格式文本", chapters.ExportBookText(book.Id, "md").Contains("## 第1章 启程"));
        Check("章节标题格式化不重复", ChapterFileService.FormatChapterHeading(1, "第1章") == "第1章"
            && ChapterFileService.FormatChapterHeading(1, "启程") == "第1章 启程"
            && ChapterFileService.FormatChapterHeading(2, "") == "第2章");

        Console.WriteLine("[章节历史版本]");
        chapters.CreateChapter(book.Id, 3, "版本章", "第一版正文");
        var v2 = chapters.ReadChapter(book.Id, 3)!;
        v2.Content = "第二版正文内容";
        chapters.SaveChapter(book.Id, v2);
        var snaps = chapters.ListSnapshots(book.Id, 3);
        Check("保存生成快照", snaps.Count == 1, $"实际 {snaps.Count}");
        Check("快照保留旧内容", snaps.Count == 1 && chapters.ReadSnapshot(book.Id, 3, snaps[0].FileName)?.Content == "第一版正文");
        Check("快照含标题与字数", snaps.Count == 1 && snaps[0].Title == "版本章" && snaps[0].WordCount == 5);

        var v3 = chapters.ReadChapter(book.Id, 3)!;
        v3.Content = "第三版正文内容";
        chapters.SaveChapter(book.Id, v3);
        var snaps2 = chapters.ListSnapshots(book.Id, 3);
        Check("多次保存累加快照", snaps2.Count == 2, $"实际 {snaps2.Count}");
        Check("最新快照在前", snaps2.Count == 2 && chapters.ReadSnapshot(book.Id, 3, snaps2[0].FileName)?.Content == "第二版正文内容");

        bool restored = chapters.RestoreSnapshot(book.Id, 3, snaps2[1].FileName);
        Check("恢复历史版本", restored && chapters.ReadChapter(book.Id, 3)!.Content == "第一版正文");
        Check("恢复前保存当前内容", chapters.ListSnapshots(book.Id, 3).Count == 3);

        for (int i = 0; i < 14; i++)
        {
            var ch = chapters.ReadChapter(book.Id, 3)!;
            ch.Content = "循环版本 " + i;
            chapters.SaveChapter(book.Id, ch);
        }
        Check("快照数量上限", chapters.ListSnapshots(book.Id, 3).Count == ChapterFileService.MaxSnapshotsPerChapter, $"实际 {chapters.ListSnapshots(book.Id, 3).Count}");

        Console.WriteLine("[每日码字统计]");
        string statsPath = Path.Combine(root, "stats-test.json");
        var stats = new WritingStatsStore(statsPath);
        Check("默认每日目标", stats.Stats.DailyGoal == 2000);
        Check("累加今日码字", stats.AddWords(500) == 500 && stats.Stats.TotalWords == 500);
        Check("再次累加", stats.AddWords(300) == 800 && stats.Stats.TotalWords == 800);
        Check("忽略非正增量", stats.AddWords(0) == 800 && stats.AddWords(-10) == 800);
        stats.SetGoal(1500);
        Check("设置每日目标", stats.Stats.DailyGoal == 1500 && stats.GoalPercent() == 53, $"百分比 {stats.GoalPercent()}");
        var reloadedStats = new WritingStatsStore(statsPath);
        Check("统计持久化", reloadedStats.Stats.WordsToday == 800 && reloadedStats.Stats.TotalWords == 800 && reloadedStats.Stats.DailyGoal == 1500);
        reloadedStats.Stats.Date = "2000-01-01";
        Check("跨天重置今日字数", reloadedStats.RollDate() && reloadedStats.Stats.WordsToday == 0 && reloadedStats.Stats.Date == DateTime.Now.ToString("yyyy-MM-dd"));
        Check("每日历史记录", reloadedStats.Stats.History.Exists(d => d.Words == 800));

        string streakPath = Path.Combine(root, "streak-test.json");
        var streakStats = new WritingStatsStore(streakPath);
        var today = DateTime.Today;
        streakStats.Stats.Date = today.ToString("yyyy-MM-dd");
        streakStats.Stats.WordsToday = 500;
        streakStats.Stats.History = new List<DailyWords>
        {
            new() { Date = today.AddDays(-1).ToString("yyyy-MM-dd"), Words = 1000 },
            new() { Date = today.AddDays(-2).ToString("yyyy-MM-dd"), Words = 1200 },
            new() { Date = today.AddDays(-4).ToString("yyyy-MM-dd"), Words = 800 },
        };
        Check("连续码字天数", streakStats.CurrentStreak() == 3, $"实际 {streakStats.CurrentStreak()}");
        Check("最长连续码字", streakStats.LongestStreak() == 3, $"实际 {streakStats.LongestStreak()}");
        var week = streakStats.LastDays(7);
        Check("近7日码字趋势", week.Count == 7 && week[6].Words == 500 && week[5].Words == 1000 && week[2].Words == 800 && week[0].Words == 0);
        streakStats.Stats.WordsToday = 0;
        Check("今日未写保留连续天数", streakStats.CurrentStreak() == 2, $"实际 {streakStats.CurrentStreak()}");
    }
    static async Task TestChatAgent(IServiceProvider provider, BookWorkspaceStore store)
    {
        Console.WriteLine("[ChatAgent]");
        var agent = provider.GetRequiredService<ChatAgentService>();
        var book = store.CreateBook(new Book { Title = "Agent测试", Genre = "xuanhuan", Premise = "少年逆袭" });

        var docResult = await agent.SendAsync(book.Id, "请帮我生成大纲", null);
        Check("Agent 调用工具", docResult.Ok && docResult.Tools.Exists(t => t.Name == "generate_doc"), docResult.Error);
        Check("Agent 返回总结文本", docResult.Text.Contains("已完成（generate_doc）"), docResult.Text);
        Check("Agent 写入大纲文件", store.ReadOutline(book.Id).Length > 20);
        Check("Agent 记录用量", docResult.Usage.TotalTokens > 0);

        var searchResult = await agent.SendAsync(book.Id, "搜索一下主角", null);
        Check("Agent 搜索工具", searchResult.Ok && searchResult.Tools.Exists(t => t.Name == "search_book"), searchResult.Error);
        Check("Agent 工具参数透传", searchResult.Tools.Exists(t => t.Name == "search_book" && t.Arguments.Contains("主角")));

        var consistency = await agent.SendAsync(book.Id, "检查设定一致性", null);
        Check("Agent 一致性工具", consistency.Ok && consistency.Tools.Exists(t => t.Name == "check_consistency"), consistency.Error);

        var streamed = new StringBuilder();
        var toolEvents = 0;
        var callbacks = new ChatAgentCallbacks
        {
            OnText = delta => streamed.Append(delta),
            OnToolStart = _ => toolEvents++,
            OnToolEnd = _ => toolEvents++,
        };
        var stats = await agent.SendAsync(book.Id, "查看作品统计", null, callbacks);
        Check("Agent 回调流式文本", streamed.Length > 0 && streamed.ToString().Contains("已完成"));
        Check("Agent 工具开始/结束事件", toolEvents == 2, $"事件数 {toolEvents}");
        Check("Agent 统计工具", stats.Ok && stats.Tools.Exists(t => t.Name == "get_stats"), stats.Error);

        var growthView = await agent.SendAsync(book.Id, "查看人物成长记录", null);
        Check("Agent 人物成长工具", growthView.Ok && growthView.Tools.Exists(t => t.Name == "character_growth"), growthView.Error);

        var growthUpdate = await agent.SendAsync(book.Id, "更新人物 林砚 性格 更加沉默寡言", null);
        Check("Agent 更新人物工具", growthUpdate.Ok && growthUpdate.Tools.Exists(t => t.Name == "update_character"), growthUpdate.Error);
        var updated = provider.GetRequiredService<MemoryStore>().Load(book.Id);
        Check("Agent 更新人物写入设定", updated.Characters.Exists(p => p.Name == "林砚" && p.Personality.Contains("沉默寡言")));
        Check("Agent 更新人物记录成长", updated.CharacterGrowth.Exists(g => g.CharacterName == "林砚" && g.Type == GrowthType.Personality));

        var empty = await agent.SendAsync("", "你好", null);
        Check("Agent 无作品时返回错误", !empty.Ok && empty.Error.Length > 0);
    }

    static async Task TestChapterTools(IServiceProvider provider, BookWorkspaceStore store)
    {
        Console.WriteLine("[章节删除与重写工具]");
        var agent = provider.GetRequiredService<ChatAgentService>();
        var chapters = provider.GetRequiredService<ChapterFileService>();
        var memory = provider.GetRequiredService<MemoryStore>();
        var pipeline = provider.GetRequiredService<NovelPipeline>();
        var state = provider.GetRequiredService<StudioState>();
        var book = store.CreateBook(new Book { Title = "章节工具测试", Genre = "xuanhuan", Premise = "测试删除与重写章节" });
        chapters.CreateChapter(book.Id, 1, "第一章", "第一章正文，主角启程。");
        chapters.CreateChapter(book.Id, 2, "旧章名", "第二版旧正文，主角在渡口等待。");
        chapters.CreateChapter(book.Id, 3, "待删章", "第三章正文，即将被删除。");

        var ch2 = chapters.ReadChapter(book.Id, 2)!;
        ch2.Content = "第二版旧正文，主角在渡口等待并拿到线索。";
        ch2.AuditScore = 55;
        chapters.SaveChapter(book.Id, ch2);
        store.SaveAudit(book.Id, new AuditResult
        {
            ChapterNumber = 2,
            Score = 55,
            Summary = "旧审校",
            Issues = { new AuditIssue { Dimension = "节奏", Description = "旧问题" } },
        });
        memory.ApplyExtraction(book.Id, 2, "旧章名", new MemoryExtractionResult
        {
            Summary = new ExtractSummary { Summary = "旧章摘要" },
            Memories = { new ExtractMemory { Type = "plot", Title = "旧章记忆", Content = "旧内容" } },
            Timeline = { new ExtractTimeline { Title = "旧事件", Description = "旧时间线" } },
        });
        memory.ApplyExtraction(book.Id, 3, "待删章", new MemoryExtractionResult
        {
            Summary = new ExtractSummary { Summary = "待删章摘要" },
        });
        store.SaveAudit(book.Id, new AuditResult { ChapterNumber = 3, Score = 70, Summary = "待删章审校" });

        state.SelectBook(book.Id);
        state.SelectChapter(3);

        var deleted = await agent.SendAsync(book.Id, "删除第 3 章", null);
        Check("Agent 删除章节工具", deleted.Ok && deleted.Tools.Exists(t => t.Name == "delete_chapter"), deleted.Error);
        Check("删除章节移除文件与审校", chapters.ReadChapter(book.Id, 3) is null && store.ReadAudit(book.Id, 3) is null);
        Check("删除章节清理记忆", !memory.Load(book.Id).Summaries.Exists(s => s.ChapterNumber == 3));
        state.ReloadChapters();
        Check("删除当前章后自动切换章节", state.SelectedChapterNumber.Value == 2 && state.ChapterTitle.Value == "旧章名");

        var oldContent = chapters.ReadChapter(book.Id, 2)!.Content;
        var rewritten = await agent.SendAsync(book.Id, "重写第 2 章 让主角提前出场", null);
        Check("Agent 重写章节工具", rewritten.Ok && rewritten.Tools.Exists(t => t.Name == "rewrite_chapter"), rewritten.Error);
        var after = chapters.ReadChapter(book.Id, 2);
        Check("重写章节保留标题并更新正文", after is not null && after.Title == "旧章名" && after.Content != oldContent && after.WordCount > 0);
        Check("重写章节重置状态与审校", after!.Status == ChapterStatus.Draft && after.AuditScore is null && store.ReadAudit(book.Id, 2) is null);
        Check("重写章节保留历史版本", chapters.ListSnapshots(book.Id, 2).Count >= 1);
        var cleaned = memory.Load(book.Id);
        Check("重写章节清理旧记忆", !cleaned.Summaries.Exists(s => s.ChapterNumber == 2)
            && !cleaned.Memories.Exists(m => m.ChapterNumber == 2) && !cleaned.Timeline.Exists(t => t.ChapterNumber == 2));

        bool threw = false;
        try { await pipeline.RewriteChapterAsync(book.Id, 99); }
        catch (InvalidOperationException) { threw = true; }
        Check("重写不存在章节报错", threw);

        string rewritePrompt = PromptTemplates.WriterPrompt(new Book { Title = "测试", Genre = "xuanhuan" }, GenreLibrary.Get("xuanhuan"),
            "大纲", "记忆", "文风", "规则", 2, "旧章名", null, "要求", 0, null, "原始章节正文");
        Check("重写提示词包含原稿参考", rewritePrompt.Contains("待重写章节原稿") && rewritePrompt.Contains("原始章节正文"));
        Check("工具显示名称", StudioState.ToolDisplayName("delete_chapter") == "删除章节"
            && StudioState.ToolDisplayName("rewrite_chapter") == "重写章节");
    }

    static async Task TestAgentExtraTools(IServiceProvider provider, BookWorkspaceStore store)
    {
        Console.WriteLine("[Agent 扩展工具]");
        var chapters = provider.GetRequiredService<ChapterFileService>();
        var memory = provider.GetRequiredService<MemoryStore>();
        var agent = new ChatAgentService(
            store,
            chapters,
            memory,
            provider.GetRequiredService<LlmService>(),
            provider.GetRequiredService<NovelPipeline>(),
            provider.GetRequiredService<SkillRegistry>(),
            provider.GetRequiredService<BookSearchService>(),
            provider.GetRequiredService<BookExportService>(),
            provider.GetRequiredService<McpToolService>(),
            provider.GetRequiredService<StyleTrainingService>(),
            provider.GetRequiredService<BookDeconstructionService>(),
            provider.GetRequiredService<SelfCheckService>(),
            new FakeBookExploreService());
        var book = store.CreateBook(new Book { Title = "工具扩展测试", Genre = "xuanhuan", Premise = "扩展 Agent 工具" });
        string sample = string.Concat(Enumerable.Repeat("雨声压住长街，林砚贴着墙根停下，听见屋里有人压低声音谈一笔旧物交易，铜牌在袖中发凉。", 8));
        chapters.CreateChapter(book.Id, 1, "夜探", sample);
        chapters.CreateChapter(book.Id, 2, "旧识", "第二版正文，旧识在灯下等他。");
        var ch2 = chapters.ReadChapter(book.Id, 2)!;
        ch2.Content = "第二版新正文，旧识把暗号推过桌面。";
        chapters.SaveChapter(book.Id, ch2);

        memory.SaveForeshadowing(book.Id, new List<Foreshadowing>
        {
            new() { Id = "f1", Title = "旧铜牌", Description = "铜牌来历", PlantedChapter = 1, Status = ForeshadowingStatus.Planted },
        });
        memory.SaveSubplots(book.Id, new List<Subplot>
        {
            new() { Id = "sp1", Title = "调查旧案", Description = "追查七年前旧案", Line = "A", StartChapter = 1, Status = SubplotStatus.Active },
        });

        var style = await agent.SendAsync(book.Id, "用第1章训练文风", null);
        Check("Agent 文风训练工具", style.Ok && style.Tools.Exists(t => t.Name == "train_style"), style.Error);
        Check("Agent 文风训练写入指南", store.ReadStyleGuide(book.Id).Contains("# 文风指南") && store.ReadStyleTraining(book.Id) is not null);

        var decon = await agent.SendAsync(book.Id, "拆书第1章", null);
        Check("Agent 拆书工具", decon.Ok && decon.Tools.Exists(t => t.Name == "deconstruct_book"), decon.Error);
        Check("Agent 拆书写入报告", store.ReadDeconstruction(book.Id).Contains("# 拆书报告") && store.ReadDeconstructionSummary(book.Id) is not null);

        var check = await agent.SendAsync(book.Id, "运行自检查", null);
        Check("Agent 自检查工具", check.Ok && check.Tools.Exists(t => t.Name == "run_self_check"), check.Error);
        Check("Agent 自检查返回报告", check.Text.Contains("自检查完成") && check.Text.Contains("工具扩展测试"));

        var versions = await agent.SendAsync(book.Id, "查看第2章历史版本", null);
        Check("Agent 章节版本工具", versions.Ok && versions.Tools.Exists(t => t.Name == "list_chapter_versions"), versions.Error);
        Check("Agent 版本列表内容", versions.Text.Contains("历史版本") && versions.Text.Contains("第 2 章"));

        var restore = await agent.SendAsync(book.Id, "恢复第2章历史版本", null);
        Check("Agent 恢复版本工具", restore.Ok && restore.Tools.Exists(t => t.Name == "restore_chapter_version"), restore.Error);
        var restored = chapters.ReadChapter(book.Id, 2)!;
        Check("Agent 恢复版本内容", restored.Content.Contains("第二版正文") && chapters.ListSnapshots(book.Id, 2).Count >= 2);

        var fore = await agent.SendAsync(book.Id, "把伏笔「旧铜牌」标记为已回收", null);
        Check("Agent 更新伏笔工具", fore.Ok && fore.Tools.Exists(t => t.Name == "update_foreshadowing"), fore.Error);
        var savedFore = memory.Load(book.Id).Foreshadowing.Find(f => f.Title == "旧铜牌");
        Check("Agent 更新伏笔状态", savedFore is not null && savedFore!.Status == ForeshadowingStatus.Resolved && savedFore.Payoff.Length > 0);

        var subplot = await agent.SendAsync(book.Id, "更新支线「调查旧案」暂停", null);
        Check("Agent 更新支线工具", subplot.Ok && subplot.Tools.Exists(t => t.Name == "update_subplot"), subplot.Error);
        var savedSubplot = memory.Load(book.Id).Subplots.Find(sp => sp.Title == "调查旧案");
        Check("Agent 更新支线状态", savedSubplot is not null && savedSubplot!.Status == SubplotStatus.Paused && savedSubplot.Progress.Length > 0);

        var target = await agent.SendAsync(book.Id, "把全书目标调整为 200 章，每章 4000 字", null);
        Check("Agent 调整目标工具", target.Ok && target.Tools.Exists(t => t.Name == "set_book_target"), target.Error);
        var savedBook = store.LoadBook(book.Id)!;
        Check("Agent 调整目标写入", savedBook.TargetChapterCount == 200 && savedBook.WordsPerChapter == 4000);

        var explore = await agent.SendAsync(book.Id, "探索网络书籍", null);
        Check("Agent 探索书库工具", explore.Ok && explore.Tools.Exists(t => t.Name == "explore_web_books"), explore.Error);
        Check("Agent 探索书库结果", explore.Text.Contains("[98]") && explore.Text.Contains("A Tale of Two Cities"));

        var styleWeb = await agent.SendAsync(book.Id, "用网络书籍 98 训练文风", null);
        Check("Agent 网络书籍训练文风", styleWeb.Ok && styleWeb.Tools.Exists(t => t.Name == "train_style")
            && store.ReadStyleTraining(book.Id)?.ReferenceChars > 100 && store.ReadStyleTraining(book.Id)?.SampleChapters.Count == 0, styleWeb.Error);

        var deconWeb = await agent.SendAsync(book.Id, "拆书网络书籍 98", null);
        Check("Agent 网络书籍拆书", deconWeb.Ok && deconWeb.Tools.Exists(t => t.Name == "deconstruct_book")
            && store.ReadDeconstructionSummary(book.Id)?.ReferenceChars > 100, deconWeb.Error);

        Check("扩展工具显示名称", StudioState.ToolDisplayName("train_style") == "文风训练"
            && StudioState.ToolDisplayName("deconstruct_book") == "拆书"
            && StudioState.ToolDisplayName("run_self_check") == "自检查"
            && StudioState.ToolDisplayName("list_chapter_versions") == "章节版本"
            && StudioState.ToolDisplayName("restore_chapter_version") == "恢复版本"
            && StudioState.ToolDisplayName("update_foreshadowing") == "更新伏笔"
            && StudioState.ToolDisplayName("update_subplot") == "更新支线"
            && StudioState.ToolDisplayName("set_book_target") == "调整目标"
            && StudioState.ToolDisplayName("explore_web_books") == "探索书库");
    }

    static async Task TestBots(IServiceProvider provider, BookWorkspaceStore store)
    {
        Console.WriteLine("[多 Bot]");
        var llm = provider.GetRequiredService<LlmService>();
        var agent = provider.GetRequiredService<ChatAgentService>();
        var config = provider.GetRequiredService<AppConfigStore>();
        var sessions = provider.GetRequiredService<SessionHistoryStore>();

        var book = store.CreateBook(new Book { Title = "Bot测试", Genre = "xuanhuan", Premise = "多 Bot 协作" });
        Check("默认 Bot 自动创建", book.Bots.Count >= 4 && book.Bots.Exists(b => b.Id == "bot_companion") && book.Bots.Exists(b => b.Id == "bot_writer"));
        Check("默认选中 Bot", !string.IsNullOrWhiteSpace(book.ActiveBotId) && book.Bots.Exists(b => b.Id == book.ActiveBotId));
        Check("默认 Bot 字段完整", book.Bots.TrueForAll(b => !string.IsNullOrWhiteSpace(b.Name) && !string.IsNullOrWhiteSpace(b.Role) && !string.IsNullOrWhiteSpace(b.Persona)));

        string legacyId = "book_legacy";
        Directory.CreateDirectory(store.GetBookDir(legacyId));
        File.WriteAllText(Path.Combine(store.GetBookDir(legacyId), "book.json"),
            "{\"id\":\"book_legacy\",\"title\":\"旧作品\",\"genre\":\"xuanhuan\"}", new UTF8Encoding(false));
        var legacy = store.LoadBook(legacyId);
        Check("旧作品补齐默认 Bot", legacy is not null && legacy!.Bots.Count >= 4 && !string.IsNullOrWhiteSpace(legacy.ActiveBotId));
        store.DeleteBook(legacyId);

        var other = store.CreateBook(new Book { Title = "Bot测试二" });
        Check("不同作品的 Bot 相互独立", !ReferenceEquals(book.Bots, other.Bots) && other.Bots.Count >= 4);
        store.DeleteBook(other.Id);

        book.Bots.Add(new BotDefinition
        {
            Id = "bot_custom",
            Name = "设定师",
            Emoji = "🧭",
            Role = "设定管理",
            Persona = "专门维护世界观规则。",
        });
        store.SaveBook(book);
        var reloaded = store.LoadBook(book.Id);
        Check("Bot 列表持久化", reloaded is not null && reloaded!.Bots.Exists(b => b.Id == "bot_custom" && b.Role == "设定管理"));

        var custom = book.Bots.Find(b => b.Id == "bot_custom")!;
        var prompt = PromptTemplates.ChatSystemPrompt(book, GenreLibrary.Get(book.Genre), "状态", null, custom);
        Check("Bot 人设注入提示词", prompt.Contains("设定师") && prompt.Contains("设定管理") && prompt.Contains("专门维护世界观规则"));
        var plain = PromptTemplates.ChatSystemPrompt(book, GenreLibrary.Get(book.Genre), "状态", null);
        Check("无 Bot 提示词兼容", plain.Contains("墨语") && !plain.Contains("当前 Bot 身份"));

        string profileId = config.Config.Profiles[0].Id;
        Check("模型配置解析", llm.ResolveProfile(profileId).Id == profileId
            && llm.ResolveProfile("").Id == llm.Config.Id
            && llm.ResolveProfile("missing").Id == llm.Config.Id);

        var botReply = await agent.SendAsync(book.Id, "请帮我生成大纲", null, null, default, custom);
        Check("Bot 对话执行", botReply.Ok && botReply.Tools.Exists(t => t.Name == "generate_doc"), botReply.Error);

        var state = provider.GetRequiredService<StudioState>();
        state.SelectBook(book.Id);
        Check("工作台加载本书 Bot", state.BotList.Value.Count == state.BookBots().Count && state.ActiveBot() is not null);
        Check("工作台默认 Bot", state.ActiveBotName() == "共创助手");

        state.NewBot();
        Check("打开新建 Bot 表单", state.BotEditorOpen.Value && state.ShowBots.Value && state.EditingBotId.Value == "");
        int beforeInvalid = state.BotList.Value.Count;
        state.BotNameInput.Value = "   ";
        state.SaveBot();
        Check("Bot 名称必填", state.BotList.Value.Count == beforeInvalid && state.BotEditorOpen.Value);

        state.BotNameInput.Value = "剧情顾问";
        state.BotEmojiInput.Value = "🧩";
        state.BotRoleInput.Value = "剧情节奏";
        state.BotPersonaInput.Value = "专门检查剧情节奏与章末钩子。";
        state.BotModelProfileId.Value = profileId;
        state.SaveBot();
        var created = state.BookBots().Find(b => b.Name == "剧情顾问");
        Check("创建自定义 Bot", created is not null && created!.Emoji == "🧩" && created.Role == "剧情节奏" && created.ModelProfileId == profileId);
        Check("新建 Bot 自动选中", created is not null && state.ActiveBotId.Value == created!.Id);
        Check("自定义 Bot 持久化", store.LoadBook(book.Id)!.Bots.Exists(b => b.Name == "剧情顾问" && b.ModelProfileId == profileId));
        Check("新建后关闭表单", !state.BotEditorOpen.Value);

        var writer = state.BookBots().Find(b => b.Id == "bot_writer")!;
        state.SelectBot(writer.Id);
        Check("切换 Bot", state.ActiveBotId.Value == writer.Id && state.ActiveBotName() == "主笔");
        Check("切换 Bot 持久化", store.LoadBook(book.Id)!.ActiveBotId == writer.Id);
        Check("切换 Bot 会话同步", sessions.Load(state.CurrentSessionId.Value)?.BotId == writer.Id);

        state.SendCommand("/bot 剧情顾问");
        Check("指令切换 Bot", state.ActiveBotName() == "剧情顾问");
        state.SendCommand("/bot 99");
        Check("未知 Bot 不影响当前", state.ActiveBotName() == "剧情顾问");

        state.EditBot(created!.Id);
        Check("编辑表单回填", state.BotEditorOpen.Value && state.EditingBotId.Value == created.Id
            && state.BotNameInput.Value == "剧情顾问" && state.BotModelProfileId.Value == profileId);
        state.BotNameInput.Value = "剧情顾问·改";
        state.BotPersonaInput.Value = "专注节奏诊断。";
        state.SaveBot();
        var edited = state.BookBots().Find(b => b.Id == created.Id);
        Check("保存编辑 Bot", edited is not null && edited!.Name == "剧情顾问·改" && edited.Persona == "专注节奏诊断。");
        Check("编辑 Bot 持久化", store.LoadBook(book.Id)!.Bots.Exists(b => b.Id == created.Id && b.Name == "剧情顾问·改"));

        state.SelectBot("bot_editor");
        state.NewSession();
        string editorSessionId = state.CurrentSessionId.Value;
        state.SendCommand("/help");
        Check("新会话保存后刷新会话列表", state.SessionList.Value.Exists(s => s.Id == editorSessionId));
        state.NewSession();
        state.SelectBot("bot_companion");
        state.SwitchSession(editorSessionId);
        Check("切换回历史会话恢复 Bot", state.ActiveBotName() == "审校");
        Check("会话记录 Bot 归属", sessions.Load(editorSessionId)?.BotId == "bot_editor");

        state.SelectBot("bot_writer");
        state.CommandInput.Value = "查看作品统计";
        state.SubmitCommand();
        for (int i = 0; i < 200 && state.Busy.Value; i++) await Task.Delay(20);
        var botLine = state.Chat.Value.LastOrDefault(m => m.IsAssistant && m.BotName == "主笔");
        Check("工作台对话完成", !state.Busy.Value);
        Check("工作台对话记录 Bot 归属", botLine is not null && botLine!.BotId == "bot_writer" && botLine.Text.Length > 0, botLine?.Text ?? "");

        state.DeleteBot(created.Id);
        Check("删除 Bot", !state.BookBots().Exists(b => b.Id == created.Id));
        while (state.BookBots().Count > 1)
        {
            var last = state.BookBots()[state.BookBots().Count - 1];
            state.DeleteBot(last.Id);
        }
        var only = state.BookBots()[0];
        state.DeleteBot(only.Id);
        Check("至少保留一个 Bot", state.BookBots().Count == 1);
    }

    static void TestBookRoot(IServiceProvider provider, BookWorkspaceStore store)
    {
        Console.WriteLine("[作品根目录]");
        var state = provider.GetRequiredService<StudioState>();
        var config = provider.GetRequiredService<AppConfigStore>();
        string original = store.BooksRoot;
        string parent = Path.GetDirectoryName(original)!;
        string alt = Path.Combine(parent, "books-alt");
        string conflict = Path.Combine(parent, "books-conflict");
        string bookId = store.ListBooks().FirstOrDefault()?.Id ?? "";

        Check("初始根目录状态", state.BookRootPath() == original && state.BookRootInput.Value == original);

        state.BookRootInput.Value = "   ";
        state.SaveBookRoot();
        Check("根目录不能为空", store.BooksRoot == original && state.BookRootInput.Value == original);

        state.BookRootInput.Value = alt;
        state.SaveBookRoot();
        Check("保存自定义根目录", string.Equals(store.BooksRoot, Path.GetFullPath(alt), StringComparison.OrdinalIgnoreCase));
        Check("根目录配置持久化", string.Equals(config.Config.BooksRoot, Path.GetFullPath(alt), StringComparison.OrdinalIgnoreCase));
        Check("现有作品迁移到新目录", bookId.Length > 0
            && File.Exists(Path.Combine(alt, bookId, "book.json"))
            && !Directory.Exists(Path.Combine(original, bookId)));
        Check("迁移后仍可读取作品", bookId.Length > 0 && store.ListBooks().Exists(b => b.Id == bookId) && store.LoadBook(bookId) is not null);
        Check("自定义根目录文案", state.IsCustomBookRoot() && state.BookRootModeText() == "自定义目录");

        var fresh = store.CreateBook(new Book { Title = "新目录作品" });
        Check("新作品写入自定义根目录", Directory.Exists(Path.Combine(alt, fresh.Id)) && File.Exists(Path.Combine(alt, fresh.Id, "book.json")));

        if (bookId.Length > 0)
        {
            Directory.CreateDirectory(Path.Combine(conflict, bookId));
            state.BookRootInput.Value = conflict;
            state.SaveBookRoot();
            Check("目标目录冲突时拒绝迁移", string.Equals(store.BooksRoot, Path.GetFullPath(alt), StringComparison.OrdinalIgnoreCase)
                && File.Exists(Path.Combine(alt, bookId, "book.json"))
                && store.ListBooks().Exists(b => b.Id == bookId));
            if (Directory.Exists(conflict)) Directory.Delete(conflict, true);
        }

        state.BookRootInput.Value = original;
        state.SaveBookRoot();
        Check("切回原根目录迁移作品", string.Equals(store.BooksRoot, Path.GetFullPath(original), StringComparison.OrdinalIgnoreCase)
            && bookId.Length > 0
            && File.Exists(Path.Combine(original, bookId, "book.json"))
            && File.Exists(Path.Combine(original, fresh.Id, "book.json"))
            && !Directory.Exists(Path.Combine(alt, bookId)));
        Check("切回后配置同步", string.Equals(config.Config.BooksRoot, Path.GetFullPath(original), StringComparison.OrdinalIgnoreCase));
        if (Directory.Exists(alt) && Directory.GetFileSystemEntries(alt).Length == 0) Directory.Delete(alt);
    }

    static async Task TestPipeline(BookWorkspaceStore store, ChapterFileService chapters, MemoryStore memory, NovelPipeline pipeline)
    {
        Console.WriteLine("[NovelPipeline]");
        var book = store.CreateBook(new Book { Title = "流水线测试", Genre = "xuanhuan", Premise = "复仇" });
        var progressEvents = new List<PipelineStage>();
        var streamEvents = new List<StreamEvent>();

        var result = await pipeline.RunChapterAsync(
            book.Id, 1, "夜探", null,
            new SynchronousProgress<PipelineProgress>(p => progressEvents.Add(p.Stage)),
            default,
            ev => streamEvents.Add(ev));

        Check("流水线成功", result.Success, result.Error ?? "");
        Check("等待审阅", result.AwaitingReview);
        Check("有正文", result.Content!.Length > 100);
        Check("确定性校验执行", result.Validation is not null);
        Check("审校执行", result.Audit is not null && result.Audit!.Score > 0);
        Check("阶段顺序包含 Writer", progressEvents.Contains(PipelineStage.Writer));

        var writerDeltas = string.Concat(streamEvents.FindAll(e => e.Kind == StreamEventKind.Delta && e.Label.Contains("写手")).ConvertAll(e => e.Text));
        Check("流式输出包含写作增量", writerDeltas.Length > 100, $"增量字数 {writerDeltas.Length}");
        Check("流式输出含开始与结束事件",
            streamEvents.Exists(e => e.Kind == StreamEventKind.Begin) && streamEvents.Exists(e => e.Kind == StreamEventKind.End));
        Check("流式写作内容完整", writerDeltas.Contains("夜色压下来"));

        var chapter = chapters.ReadChapter(book.Id, 1);
        Check("章节已保存", chapter is not null && chapter!.Status == ChapterStatus.Draft && chapter.AuditScore > 0);

        var savedAudit = store.ReadAudit(book.Id, 1);
        Check("审校结果已保存", savedAudit is not null);

        var stats = pipeline.GetStats(book.Id);
        Check("统计", stats.ChapterCount == 1 && stats.MemoryCount >= 1 && stats.TotalWords > 0);
        Check("统计含人物成长记录", stats.GrowthCount >= 1, $"实际 {stats.GrowthCount}");

        await pipeline.GenerateCharactersAsync(book.Id);
        var structured = memory.Load(book.Id).Characters;
        Check("人物设定结构化落库", structured.Count >= 1 && structured.Exists(p => p.Name == "林砚"), $"人数 {structured.Count}");
        var lin = structured.Find(p => p.Name == "林砚");
        Check("结构化人物含性格与说话方式", lin is not null && lin!.Traits.Count >= 2 && lin.Voice.Tone.Length > 0, lin?.Voice.Summary() ?? "");
        Check("结构化人物含行为模式与成长方向", lin is not null && lin!.BehaviorPatterns.Count >= 2 && lin.GrowthDirection.Length > 0);

        var revised = await pipeline.ReviseChapterAsync(book.Id, 1, RevisionMode.SpotFix);
        Check("修订执行", revised.Accepted && chapters.ReadChapter(book.Id, 1)!.Status == ChapterStatus.Revised);

        await pipeline.ExtractMemoryAsync(book.Id, 1);
        Check("二次记忆抽取", memory.Load(book.Id).Summaries.Count >= 1);
    }
}

/// <summary>
/// 同步调用 IProgress&lt;T&gt; 回调的收集器，避免 <see cref="Progress{T}"/> 在线程池异步投递导致的断言竞态。
/// </summary>
internal sealed class SynchronousProgress<T> : IProgress<T>
{
    readonly Action<T> _handler;
    public SynchronousProgress(Action<T> handler) => _handler = handler;
    public void Report(T value) => _handler(value);
}

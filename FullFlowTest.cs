using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using NovelAgent.Components;
using NovelAgent.Models;
using NovelAgent.Services;

namespace NovelAgent;

/// <summary>
/// 百万字全流程压力测试（离线 Mock，不消耗 API，不改动用户数据）：
/// 在临时目录生成 100 万字以上的长篇，覆盖创建、设定、章节、记忆、搜索、筛选、概览、审校、修订、
/// 全流程流水线、导出、工作台状态与对话 Agent 等现有功能，用于发现规模化后的问题。
/// </summary>
public static class FullFlowTest
{
    const int ChapterTotal = 340;
    const int WordsPerChapter = 3000;
    const int MinTotalWords = 1_000_000;

    static int _pass;
    static int _fail;
    static readonly List<string> _failures = new();
    static readonly Stopwatch _clock = new();

    static readonly string[] Names = { "林砚", "苏晚", "陆沉舟", "阿岚", "顾长风", "白鹿", "沈星回", "秦昭" };
    static readonly string[] Places = { "云岫城", "观星台", "黑水渡", "青梧巷", "归墟港", "雪线驿站", "旧齿轮工坊", "北辰书院" };
    static readonly string[] Items = { "星图碎片", "青铜罗盘", "归航密钥", "旧铜牌", "残页手札", "银砂沙漏" };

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

    static void Phase(string name)
    {
        Console.WriteLine();
        Console.WriteLine($"[{name}] ({_clock.ElapsedMilliseconds} ms)");
    }

    public static async Task<int> RunAsync()
    {
        string root = Path.Combine(Path.GetTempPath(), "novelagent-fulltest-" + Guid.NewGuid().ToString("N"));
        _clock.Restart();
        try
        {
            Directory.CreateDirectory(root);
            using var provider = StudioServiceCollectionExtensions.BuildStudioProvider(StudioOptions.ForRoot(root));
            var store = provider.GetRequiredService<BookWorkspaceStore>();
            var chapters = provider.GetRequiredService<ChapterFileService>();
            var memory = provider.GetRequiredService<MemoryStore>();
            var pipeline = provider.GetRequiredService<NovelPipeline>();
            var search = provider.GetRequiredService<BookSearchService>();
            var overviews = provider.GetRequiredService<BookOverviewFactory>();
            var exporter = provider.GetRequiredService<BookExportService>();
            var filters = provider.GetRequiredService<ChapterFilterService>();
            var agent = provider.GetRequiredService<ChatAgentService>();

            // ---------------- 1. 创建百万字作品与设定 ----------------
            Phase("创建百万字作品");
            var book = store.CreateBook(new Book
            {
                Title = "星海归途",
                Genre = "xuanhuan",
                Premise = "失落星图的继承者穿越归墟，寻找被抹去的故乡坐标。",
                TargetChapterCount = ChapterTotal,
                WordsPerChapter = WordsPerChapter,
            });
            Check("作品目标 102 万字", book.TargetWordCount == 1_020_000, $"目标 {book.TargetWordCount}");
            string outline = await pipeline.GenerateOutlineAsync(book.Id, "百万字长篇：星海归途");
            string charactersDoc = await pipeline.GenerateCharactersAsync(book.Id, "八位核心角色");
            string worldDoc = await pipeline.GenerateWorldAsync(book.Id, "星图与归墟世界观");
            Check("生成大纲", outline.Length > 20);
            Check("生成人物设定", charactersDoc.Length > 20);
            Check("生成世界观", worldDoc.Length > 20);
            store.SaveOutline(book.Id, store.ReadOutline(book.Id) + "\n\n- 百万字压力测试标记：星海归途全流程校验锚点\n");
            store.SaveStyleGuide(book.Id, "# 文风指南\n\n- 冷峻克制，短句推进，对白留白。\n- 每章结尾保留悬念钩子。\n");

            // ---------------- 2. 批量生成 340 章正文（100 万字以上） ----------------
            Phase("生成 340 章正文");
            string now = JsonUtil.Now();
            for (int n = 1; n <= ChapterTotal; n++)
            {
                var chapter = new Chapter
                {
                    Number = n,
                    Title = $"星海夜航之{n}",
                    Content = BuildChapterContent(n),
                    Status = n % 10 == 0 ? ChapterStatus.Approved : n % 5 == 0 ? ChapterStatus.Revised : ChapterStatus.Draft,
                    AuditScore = 80 + (n % 18),
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                chapters.SaveChapter(book.Id, chapter);
            }
            var infos = chapters.ListChapters(book.Id);
            long totalWords = infos.Sum(c => (long)c.WordCount);
            Check("章节数量 340", infos.Count == ChapterTotal, $"实际 {infos.Count}");
            Check("全书字数达到百万", totalWords >= MinTotalWords, $"实际 {totalWords:N0}");
            Check("每章字数达到目标", infos.All(c => c.WordCount >= WordsPerChapter - 50), $"最短 {infos.Min(c => c.WordCount)}");
            Check("章节编号与标题连续", infos[0].Number == 1 && infos[^1].Number == ChapterTotal && infos[122].Title.Contains("星海夜航之123"));
            Check("章节状态筛选", filters.Normalize("approved") == "approved" && filters.Apply(infos, "approved", WordsPerChapter).Count == 34);
            int shortCount = filters.Apply(infos, "short", WordsPerChapter).Count;
            Check("字数筛选可用", shortCount == 0 && filters.Apply(infos, "all", WordsPerChapter).Count == infos.Count, $"偏短 {shortCount}");

            // ---------------- 3. 百万字级长篇记忆 ----------------
            Phase("构建长篇记忆");
            var bundle = BuildLargeMemory(book.Id);
            memory.SaveCharacters(book.Id, bundle.Characters);
            memory.SaveStates(book.Id, bundle.CharacterStates);
            memory.SaveGrowth(book.Id, bundle.CharacterGrowth);
            memory.SaveMemories(book.Id, bundle.Memories);
            memory.SaveForeshadowing(book.Id, bundle.Foreshadowing);
            memory.SaveSubplots(book.Id, bundle.Subplots);
            memory.SaveTimeline(book.Id, bundle.Timeline);
            memory.SaveSummaries(book.Id, bundle.Summaries);
            var loadedMemory = memory.Load(book.Id);
            Check("记忆持久化", loadedMemory.Summaries.Count == ChapterTotal && loadedMemory.Memories.Count >= 50
                && loadedMemory.Foreshadowing.Count >= 20 && loadedMemory.Characters.Count >= 8, $"摘要 {loadedMemory.Summaries.Count}");
            string memoryContext = memory.BuildContext(book.Id);
            Check("长篇记忆上下文可构建", memoryContext.Length > 1000, $"长度 {memoryContext.Length}");

            // ---------------- 4. 搜索 / 概览 / 版本 ----------------
            Phase("搜索与概览");
            var sw = Stopwatch.StartNew();
            var hitsUnique = search.Search(book.Id, "星图碎片NO123");
            sw.Stop();
            long searchMs = sw.ElapsedMilliseconds;
            Check("分章关键词精确搜索", hitsUnique.Exists(h => h.Kind == SearchHitKind.Chapter && h.ChapterNumber == 123), $"命中 {hitsUnique.Count}");
            var hitsDoc = search.Search(book.Id, "星海归途全流程校验锚点");
            Check("设定文档搜索", hitsDoc.Exists(h => h.Kind == SearchHitKind.Doc));
            var hitsMemory = search.Search(book.Id, "摘要线索77");
            Check("长篇记忆搜索", hitsMemory.Exists(h => h.Kind == SearchHitKind.Memory));
            var hitsMany = search.Search(book.Id, "星图碎片");
            Check("大范围搜索条数上限", hitsMany.Count <= 80 && hitsMany.Count > 0, $"命中 {hitsMany.Count}");
            Check("百万字全文搜索耗时合理", sw.ElapsedMilliseconds < 5000, $"{sw.ElapsedMilliseconds} ms");

            var overview = overviews.Build(book, book.Id);
            Check("作品概览总字数", overview.Stats.TotalWords >= MinTotalWords && overview.Stats.ChapterCount == ChapterTotal, $"{overview.Stats.TotalWords:N0}");
            Check("作品概览进度与文本", overview.ProgressPercent == 100 && overview.WordProgressPercent == 100 && overview.TargetWordsText.Contains("万字"));
            Check("作品概览平均审校", overview.Stats.AverageAuditScore >= 80 && overview.AverageChapterText.Contains("当前均章"));

            // 历史版本：保存 → 快照 → 恢复
            var ch200 = chapters.ReadChapter(book.Id, 200)!;
            string original200 = ch200.Content;
            ch200.Content = original200 + "\n\n这是保存后产生的版本差异段。";
            chapters.SaveChapter(book.Id, ch200);
            var snaps = chapters.ListSnapshots(book.Id, 200);
            Check("百万字下保存生成快照", snaps.Count == 1 && snaps[0].WordCount == Chapter.CountWords(original200), $"快照 {snaps.Count}");
            Check("快照恢复", chapters.RestoreSnapshot(book.Id, 200, snaps[0].FileName) && chapters.ReadChapter(book.Id, 200)!.Content == original200);

            // ---------------- 5. 审校 / 修订 / 全流程流水线 ----------------
            Phase("审校修订与流水线");
            var auditResult = await pipeline.AuditChapterAsync(book.Id, 1);
            Check("审校执行", auditResult.Score > 0 && auditResult.ChapterNumber == 1);

            var pipelineWatch = Stopwatch.StartNew();
            var run = await pipeline.RunChapterAsync(book.Id, 341, "星海终局", "收束主线并留下余韵");
            pipelineWatch.Stop();
            long pipelineMs = pipelineWatch.ElapsedMilliseconds;
            Check("流水线执行成功", run.Success && run.AwaitingReview && run.Content!.Length > 50, run.Error ?? "");
            Check("流水线审校与记忆", run.Audit is not null && run.Audit!.Score > 0 && memory.Load(book.Id).Summaries.Exists(s => s.ChapterNumber == 341));
            Check("流水线在百万字书上耗时合理", pipelineWatch.ElapsedMilliseconds < 30000, $"{pipelineWatch.ElapsedMilliseconds} ms");
            var statsAfter = pipeline.GetStats(book.Id);
            Check("统计包含 341 章", statsAfter.ChapterCount == 341 && statsAfter.TotalWords >= MinTotalWords, $"章节 {statsAfter.ChapterCount} 字数 {statsAfter.TotalWords:N0}");
            var audit341 = await pipeline.AuditChapterAsync(book.Id, 341);
            Check("百万字上下文审校", audit341.Score > 0);
            var revise341 = await pipeline.ReviseChapterAsync(book.Id, 341, RevisionMode.Polish);
            Check("百万字上下文修订", revise341.Notes.Length > 0);
            await pipeline.ExtractMemoryAsync(book.Id, 341);
            Check("百万字上下文记忆抽取", memory.Load(book.Id).Summaries.Count >= 341);

            // ---------------- 6. 导出 ----------------
            Phase("导出百万字作品");
            var exportWatch = Stopwatch.StartNew();
            string mdText = chapters.ExportBookText(book.Id, "md");
            string txtText = chapters.ExportBookText(book.Id, "txt");
            exportWatch.Stop();
            long exportMs = exportWatch.ElapsedMilliseconds;
            Check("Markdown 导出完整", mdText.Length >= MinTotalWords && mdText.Contains("## 第340章") && mdText.Contains("星图碎片NO340"), $"长度 {mdText.Length}");
            Check("TXT 导出不含 Markdown 标题", txtText.Length >= MinTotalWords && !txtText.Contains("## 第1章") && txtText.Contains("星图碎片NO340"), $"长度 {txtText.Length}");
            Check("百万字导出耗时合理", exportWatch.ElapsedMilliseconds < 15000, $"{exportWatch.ElapsedMilliseconds} ms");
            var mdFile = exporter.Export(book.Id, "md");
            var txtFile = exporter.Export(book.Id, "txt");
            Check("导出文件生成", mdFile is not null && txtFile is not null && new FileInfo(mdFile!.FilePath).Length > 1_000_000 && new FileInfo(txtFile!.FilePath).Length > 1_000_000);

            // ---------------- 7. 工作台状态与界面逻辑 ----------------
            Phase("工作台状态");
            var state = provider.GetRequiredService<StudioState>();
            state.SelectBook(book.Id);
            Check("工作台加载百万字作品", state.CurrentBookTitle() == "星海归途" && state.ChaptersList.Value.Count == 341);
            Check("工作台统计字数", state.StatWords() >= MinTotalWords && state.TargetWordProgressText().Contains("%"), $"{state.StatWords():N0}");
            Check("长篇记忆摘要显示总数", state.LoreSummaryLine().Contains("摘要 341"), state.LoreSummaryLine());
            state.SelectChapter(123);
            Check("加载中段章节", state.SelectedChapterNumber.Value == 123 && state.ChapterContent.Value.Contains("星图碎片NO123"));
            state.SetChapterPreview(true);
            Check("正文阅读模式", state.IsChapterPreview() && state.PreviewTabClass().Contains("tab-btn-active"));
            state.SetChapterPreview(false);
            var beforeWords = state.CurrentWordCount();
            state.ChapterContent.Value += "\n\n端到端测试追加段落。";
            state.SaveChapterContent();
            Check("工作台保存章节", state.CurrentWordCount() > beforeWords && chapters.ReadChapter(book.Id, 123)!.Content.Contains("端到端测试追加段落"));

            state.SearchQuery.Value = "星图碎片NO123";
            state.RefreshSearch();
            Check("工作台搜索", state.SearchResults.Value.Exists(h => h.ChapterNumber == 123));
            state.ToggleMetrics();
            Check("统计详情展开", state.ShowAllMetrics.Value);
            state.ToggleMetrics();

            state.RunStatsCommand();
            state.RunCheckCommand();
            state.RunGrowthCommand("");
            Check("工作台工具指令", state.Chat.Value.Count > 0);

            // Agent 在百万字上下文下执行统计工具
            state.SelectBot("bot_companion");
            state.CommandInput.Value = "查看作品统计";
            var agentWatch = Stopwatch.StartNew();
            state.SubmitCommand();
            for (int i = 0; i < 500 && state.Busy.Value; i++) await Task.Delay(20);
            agentWatch.Stop();
            long agentMs = agentWatch.ElapsedMilliseconds;
            var botLine = state.Chat.Value.LastOrDefault(m => m.IsAssistant && m.BotName == "共创助手");
            Check("百万字上下文对话 Agent 完成", !state.Busy.Value && botLine is not null && botLine!.Text.Contains("get_stats"), botLine?.Text ?? "无回复");
            Check("百万字上下文对话耗时合理", agentWatch.ElapsedMilliseconds < 30000, $"{agentWatch.ElapsedMilliseconds} ms");

            // 直接调用 Agent 服务确认百万字上下文可构建工具调用
            var direct = await agent.SendAsync(book.Id, "检查设定一致性", null, null, default, state.ActiveBot());
            Check("Agent 百万字上下文调用工具", direct.Ok && direct.Tools.Exists(t => t.Name == "check_consistency"), direct.Error);

            // 默认标题章节：标题为「第 N 章」时导出与列表不应重复前缀
            var untitled = await pipeline.WriteChapterAsync(book.Id, 342);
            Check("默认标题章节写作", untitled.Success && untitled.Title == "第342章", untitled.Title);
            string mdUntitled = chapters.ExportBookText(book.Id, "md").Replace("\r\n", "\n");
            string txtUntitled = chapters.ExportBookText(book.Id, "txt").Replace("\r\n", "\n");
            Check("默认章节标题导出不重复", mdUntitled.Contains("## 第342章\n") && !mdUntitled.Contains("第342章 第342章")
                && !txtUntitled.Contains("第342章 第342章"));
            infos = chapters.ListChapters(book.Id);
            state.ReloadChapters();
            Check("默认标题章节列表不重复编号", state.ChapterLabel(infos[^1]) == "第342章", state.ChapterLabel(infos[^1]));

            Console.WriteLine($"  [规模] 正文 {totalWords:N0} 字 / {ChapterTotal} 章（平均 {totalWords / ChapterTotal:N0} 字/章）；" +
                $"长篇记忆：摘要 {loadedMemory.Summaries.Count}、记忆 {loadedMemory.Memories.Count}、伏笔 {loadedMemory.Foreshadowing.Count}、" +
                $"支线 {loadedMemory.Subplots.Count}、时间线 {loadedMemory.Timeline.Count}、人物 {loadedMemory.Characters.Count}");
            Console.WriteLine($"  [耗时] 精确搜索 {searchMs} ms · Mock 全流程流水线 {pipelineMs} ms · MD+TXT 导出 {exportMs} ms · 对话 Agent {agentMs} ms");

            // 导出文件清理
            try { if (mdFile is not null) File.Delete(mdFile.FilePath); } catch { }
            try { if (txtFile is not null) File.Delete(txtFile.FilePath); } catch { }
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }

        Console.WriteLine();
        Console.WriteLine($"===== 全流程测试结果：通过 {_pass}，失败 {_fail}，耗时 {_clock.Elapsed.TotalSeconds:0.0} 秒 =====");
        if (_failures.Count > 0)
        {
            Console.WriteLine("失败项：");
            foreach (var f in _failures) Console.WriteLine("  - " + f);
        }
        return _fail > 0 ? 1 : 0;
    }

    static string BuildChapterContent(int number)
    {
        string hero = Names[number % Names.Length];
        string foil = Names[(number + 3) % Names.Length];
        string elder = Names[(number + 5) % Names.Length];
        string place = Places[number % Places.Length];
        string item = Items[number % Items.Length];
        string nextPlace = Places[(number + 2) % Places.Length];

        var sb = new StringBuilder();
        void Add(string text) => sb.Append(text).Append("\n\n");

        Add($"星历第{number}日，{place}的雾气还没散尽，{hero}已经沿着石阶走到了最高处。石缝里积着昨夜未干的雨水，倒映出灰白的天光。他把衣领往上拉了拉，指尖在袖中摩挲着那件旧物——星图碎片NO{number}。这是星图碎片NO{number}第一次在他掌心发烫，像一枚被遗忘的心脏重新跳动。");
        Add($"{hero}抬头望向远处的归墟港。港口上空的云层压得很低，偶尔有一线银光从云缝里漏下来，落在一座巨大旧齿轮转动的塔尖上。他数着塔顶闪烁的次数，一共七次，和{elder}留下的手札里写的一模一样。归航密码{number:000}被他用炭笔写在袖口内侧，墨迹被汗水洇开了一点。");
        Add($"“你确定{hero}会在今晚出现？”{foil}压低声音，站在{place}的廊柱后面，手指始终没有离开腰间的短刀。{elder}没有回头，只把一盏蒙着黑布的灯往台阶边挪了挪：“他欠归墟一条命，也欠自己一个答案。今晚不来，以后就再也来不了了。”");
        Add($"{hero}没有立刻现身。他贴着墙根往前走，脚步声被潮湿的青石吞没。巷子尽头有两个人正在交换一只青铜盒子，盒盖上刻着{Items[(number + 1) % Items.Length]}的纹样。他屏住呼吸，把星图碎片NO{number}按在胸口，直到那阵灼热慢慢退成一条细线。");
        Add($"风从{nextPlace}的方向吹来，带着盐和铁锈的味道。{hero}忽然想起很多年前的那个雨夜，{elder}把他从废墟里抱出来，告诉他只要星图还在，故乡就没有真正沉没。那时他不懂这句话，如今他站在{place}的最高处，终于听见了归航的潮声。");

        string[] templates =
        {
            $"{hero}沿着{place}外围的旧栈道继续前行，木板上结着一层薄霜。每走一步，木板就发出短促的吱呀声，像是有人在暗处低声报数。他把呼吸压得很慢，数到第十七步时停下，发现前方岔路口的石灯被人重新点燃过，灯芯里还留着新鲜的松脂味。",
            $"“把你知道的说出来。”{hero}看着{foil}，声音不高，却让廊下的风都停了一瞬。{foil}沉默片刻，终于把藏在袖中的半张海图摊在石桌上。海图边缘被火烧过，残留的线条恰好指向{nextPlace}北面的暗礁，那里正是传说中归墟入口的位置。",
            $"旧齿轮工坊的大门在身后合拢，发出沉闷的回响。{hero}借着窗缝里的光辨认墙上的刻痕，那些刻痕深浅不一，像是有人用指甲一笔一笔划出来的。他在最下面一行看见了{elder}的名字，名字后面跟着一个日期，正是{number}年前的那场大火。",
            $"夜色彻底落下来时，{place}只剩下一盏灯还亮着。{hero}坐在灯下整理今日的线索：星图碎片NO{number}、归航密码{number:000}、半张被烧毁的海图，以及{foil}始终没有说出口的那半句话。他把这些东西一件件收好，听见远处传来三声钟响，钟声落定之后，城外所有的灯同时暗了下去。",
            $"“你以为星图是钥匙，其实它更像一份契约。”{elder}的声音从黑暗里传来，带着久病之后的沙哑。{hero}握紧手中的{Items[(number + 2) % Items.Length]}，没有反驳。他想起一路上那些为了星图死去的人，忽然明白归途从来不是一条路，而是一笔必须亲手偿还的旧账。",
            $"{foil}从{place}的侧门绕回来时，衣角沾着泥水，脸色却比先前平静了许多。他把一枚小小的铜哨放在{hero}面前：“如果天亮前我没有回来，你就吹响它，去{nextPlace}找守塔人。”{hero}没有去拿那枚铜哨，只是看着他的眼睛，缓缓点了点头。",
            $"远处的天际线泛起一线灰白，{place}的轮廓在晨雾里渐渐清晰。{hero}站起身，把星图碎片NO{number}轻轻放在石台上。碎片表面的纹路在晨光里缓缓流动，最终汇聚成一行细小的字迹：归航密码{number:000}已经生效，下一处坐标位于{nextPlace}的旧井之下。",
            $"{hero}把消息告诉{foil}时，对方正在擦拭那把从不离身的短刀。刀锋映出两人疲惫的脸，也映出窗外不断聚拢的乌云。“看来我们没时间休整了。”{foil}收刀入鞘，把干粮分了一半递过来，“去{nextPlace}，趁那些人还没反应过来。”",
        };

        int guard = 0;
        while (Chapter.CountWords(sb.ToString()) < WordsPerChapter + 60 && guard < 40)
        {
            string line = templates[guard % templates.Length]
                .Replace("{number}", number.ToString())
                .Replace("{place}", place)
                .Replace("{nextPlace}", nextPlace);
            Add(line);
            guard++;
        }
        return sb.ToString().TrimEnd();
    }

    static MemoryBundle BuildLargeMemory(string bookId)
    {
        string now = JsonUtil.Now();
        var bundle = new MemoryBundle();
        for (int i = 0; i < Names.Length; i++)
        {
            bundle.Characters.Add(new CharacterProfile
            {
                Id = "char_" + i,
                Name = Names[i],
                Role = i == 0 ? CharacterRole.Protagonist : i == 1 ? CharacterRole.Antagonist : CharacterRole.Supporting,
                Description = $"{Names[i]}，星海归途中的关键人物。",
                Personality = i % 2 == 0 ? "隐忍、敏锐、重承诺" : "冷静、多疑、行动果断",
                Traits = new List<string> { "克制", "警觉", "念旧" },
                Motivation = "找回被抹去的故乡坐标",
                SpeechStyle = "语速偏慢，惯用短句，很少解释自己的决定。",
                Voice = new CharacterVoice { Tone = "低沉克制", Pace = "缓慢", Vocabulary = "书面偏古", SentenceStyle = "短句" },
                BehaviorPatterns = new List<string> { "紧张时会摩挲旧铜牌", "先观察再开口" },
                Relationships = "与同伴互为后背，对旧友保持戒心。",
                GrowthDirection = "从独行走向信任他人",
                CreatedAt = now,
                UpdatedAt = now,
            });
        }
        bundle.CharacterStates.Add(new CharacterState
        {
            CharacterId = "char_0",
            CharacterName = Names[0],
            ChapterNumber = ChapterTotal,
            Location = "归墟港",
            PhysicalState = "轻伤未愈",
            MentalState = "疲惫但坚定",
            Possessions = "星图碎片",
            UpdatedAt = now,
        });
        for (int n = 1; n <= ChapterTotal; n++)
        {
            string title = $"星海夜航之{n}";
            bundle.Summaries.Add(new ChapterSummary
            {
                ChapterNumber = n,
                Title = title,
                Summary = $"第{n}章中，主角在{Places[n % Places.Length]}追查星图线索，得到摘要线索{n}，并与同伴确认下一处坐标。",
                KeyEvents = new List<string> { $"发现摘要线索{n}", "确认下一处坐标" },
                Characters = new List<string> { Names[n % Names.Length] },
                Foreshadowing = new List<string> { $"星图碎片NO{n}" },
                EndingHook = $"下一处坐标位于{Places[(n + 2) % Places.Length]}。",
                CreatedAt = now,
            });
        }
        for (int i = 1; i <= 60; i++)
        {
            bundle.Memories.Add(new MemoryEntry
            {
                Id = "mem_" + i,
                Type = (MemoryType)(i % 6),
                Title = $"关键记忆{i}",
                Content = $"这条长期记忆记录了第 {i * 5} 章前后的重要事实，包含记忆锚点{i}与人物关系变化。",
                ChapterNumber = Math.Min(ChapterTotal, i * 5),
                Importance = i % 5 == 0 ? MemoryImportance.Critical : MemoryImportance.Normal,
                Characters = new List<string> { Names[i % Names.Length] },
                CreatedAt = now,
            });
        }
        for (int i = 1; i <= 24; i++)
        {
            bool resolved = i % 3 == 0;
            bundle.Foreshadowing.Add(new Foreshadowing
            {
                Id = "fore_" + i,
                Title = $"伏笔线索{i}",
                Description = $"星图边缘的第{i}道刻痕，指向归墟深处的秘密。",
                PlantedChapter = i * 10,
                ResolvedChapter = resolved ? i * 10 + 8 : null,
                Status = resolved ? ForeshadowingStatus.Resolved : ForeshadowingStatus.Planted,
                Payoff = resolved ? "在后续章节中完成回收。" : "",
                CreatedAt = now,
                UpdatedAt = now,
            });
        }
        for (int i = 1; i <= 9; i++)
        {
            bundle.Subplots.Add(new Subplot
            {
                Id = "sub_" + i,
                Title = $"支线{i}",
                Description = $"围绕关键记忆{i}展开的支线剧情。",
                Line = i % 3 == 1 ? "A" : i % 3 == 2 ? "B" : "C",
                Status = SubplotStatus.Active,
                StartChapter = i * 7,
                LastTouchedChapter = i * 30,
                Characters = new List<string> { Names[i % Names.Length] },
                Progress = "持续推进中。",
                UpdatedAt = now,
            });
        }
        for (int i = 1; i <= 80; i++)
        {
            bundle.Timeline.Add(new TimelineEvent
            {
                Id = "time_" + i,
                ChapterNumber = Math.Min(ChapterTotal, i * 4),
                Time = $"星历第{i * 4}日",
                Title = $"时间线事件{i}",
                Description = $"第 {i * 4} 章前后的关键事件，推动主线进入下一阶段。",
                Location = Places[i % Places.Length],
                Characters = new List<string> { Names[i % Names.Length] },
                CreatedAt = now,
            });
        }
        for (int i = 1; i <= 24; i++)
        {
            bundle.CharacterGrowth.Add(new CharacterGrowthRecord
            {
                Id = "gro_" + i,
                CharacterId = "char_" + (i % Names.Length),
                CharacterName = Names[i % Names.Length],
                ChapterNumber = Math.Min(ChapterTotal, i * 12),
                Type = (GrowthType)(i % 4),
                Before = "最初的处事方式",
                After = $"第{i}阶段后的新变化",
                Evidence = $"第 {i * 12} 章的正文事件",
                Trigger = "关键事件触发",
                Importance = 3,
                CreatedAt = now,
            });
        }
        return bundle;
    }
}

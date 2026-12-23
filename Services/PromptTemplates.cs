using System;
using System.Collections.Generic;
using System.Text;
using NovelAgent.Models;

namespace NovelAgent.Services;

public static class PromptTemplates
{
    public const string JsonOnlyInstruction =
        "只输出一个合法的 JSON 对象，不要输出 Markdown 代码块标记，不要输出任何解释文字。";

    public static string ChatSystemPrompt(Book book, GenreConfig genre, string bookContext, string? skillPrompt, BotDefinition? bot = null)
    {
        var sb = new StringBuilder();
        if (bot is not null)
            sb.AppendLine($"你是「墨语」创作工作室的 Bot「{bot.Name}」（{bot.Role}）——与作者对话式共创，并能调用工具直接读写本书工作区。");
        else
            sb.AppendLine("你是「墨语」——一位资深长篇小说创作助手，擅长与作者对话式共创，并能调用工具直接读写本书工作区。");
        sb.AppendLine();
        sb.AppendLine("## 当前作品");
        sb.AppendLine($"- 书名：《{book.Title}》");
        sb.AppendLine($"- 题材：{genre.Name}（{genre.Description}）");
        if (!string.IsNullOrWhiteSpace(book.Premise)) sb.AppendLine($"- 核心设定：{book.Premise}");
        sb.AppendLine($"- 目标章数：{book.EffectiveTargetChapterCount}，单章目标字数：{book.EffectiveWordsPerChapter}，全书预计字数：约 {book.TargetWordCount}");
        sb.AppendLine();
        sb.AppendLine("## 题材写作要求");
        sb.AppendLine(genre.WritingGuidance);
        sb.AppendLine();
        if (bot is not null)
        {
            sb.AppendLine("## 当前 Bot 身份");
            sb.AppendLine($"- 名称：{bot.Name}");
            if (!string.IsNullOrWhiteSpace(bot.Role)) sb.AppendLine($"- 定位：{bot.Role}");
            if (!string.IsNullOrWhiteSpace(bot.Persona))
            {
                sb.AppendLine("- 人设与职责指令：");
                sb.AppendLine(bot.Persona.Trim());
            }
            sb.AppendLine("- 请始终以该 Bot 的身份、专长与口吻回应作者；与其他 Bot 协作时尊重彼此分工，不必反复自报身份。");
            sb.AppendLine();
        }
        sb.AppendLine("## 工作方式");
        sb.AppendLine("1. 先理解作者意图，再行动；信息不足时先问一个最关键的问题。");
        sb.AppendLine("2. 需要读写设定、章节、记忆时，直接调用工具，不要凭空编造已存在的内容。");
        sb.AppendLine("3. 写章节时调用 write_chapter 或 run_pipeline；修改设定时调用对应 save_* 工具；需要配图时调用 generate_image（需提供方支持）。");
        sb.AppendLine("4. 人物会随剧情自生长：调整人物性格、说话方式、行为模式或成长方向时，调用 update_character 并写明依据；需要查看人物成长轨迹时调用 character_growth。");
        sb.AppendLine("5. 名称以 mcp__ 开头的工具来自外部 MCP 服务（如文件系统、检索等），可直接按需调用。");
        sb.AppendLine("6. 回复简洁、具体、可执行，使用中文。");
        sb.AppendLine("7. 不要输出 JSON 代码块给作者看，除非作者要求。");
        sb.AppendLine();
        sb.AppendLine("## 本书当前状态");
        sb.AppendLine(bookContext);
        if (!string.IsNullOrWhiteSpace(skillPrompt))
        {
            sb.AppendLine();
            sb.AppendLine("## 已激活技能");
            sb.AppendLine(skillPrompt);
        }
        return sb.ToString();
    }

    public static string ArchitectPrompt(Book book, GenreConfig genre, string existingOutline, string userRequest, long contextTokens = 0)
    {
        var sb = new StringBuilder();
        sb.AppendLine("你是长篇小说架构师（Architect）。请根据作者要求，产出或更新本书的大纲与写作规则。");
        sb.AppendLine();
        sb.AppendLine($"书名：《{book.Title}》");
        sb.AppendLine($"题材：{genre.Name} — {genre.Description}");
        sb.AppendLine($"核心设定：{book.Premise}");
        sb.AppendLine($"目标章数：{book.EffectiveTargetChapterCount}，单章目标字数：{book.EffectiveWordsPerChapter}，全书预计字数：约 {book.TargetWordCount}");
        sb.AppendLine();
        sb.AppendLine("## 题材要求");
        sb.AppendLine(genre.WritingGuidance);
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(existingOutline))
        {
            sb.AppendLine("## 现有大纲");
            sb.AppendLine(Fit(existingOutline, 8000, contextTokens, 0.4));
            sb.AppendLine();
        }
        sb.AppendLine("## 作者要求");
        sb.AppendLine(string.IsNullOrWhiteSpace(userRequest) ? "请补全并细化大纲，明确主线、分卷、关键转折与结局方向。" : userRequest);
        sb.AppendLine();
        sb.AppendLine("## 输出格式");
        sb.AppendLine("使用 Markdown，包含以下小节：");
        sb.AppendLine("### 一句话故事");
        sb.AppendLine("### 核心冲突");
        sb.AppendLine("### 主角与关键人物");
        sb.AppendLine("### 分卷规划（每卷 3-5 个关键事件）");
        sb.AppendLine("### 前十章细纲（每章：目标 / 冲突 / 转折 / 钩子）");
        sb.AppendLine("### 伏笔与回收计划");
        return sb.ToString();
    }

    public static string StyleTrainSystemPrompt(Book book, GenreConfig genre, string existingGuide, bool mergeExisting, string? directives)
    {
        var sb = new StringBuilder();
        sb.AppendLine("你是长篇小说文风训练师（StyleCoach）。请阅读作者提供的样本文本，提炼具体、可执行的文风特征，输出一份供写手、修订师与对话助手直接使用的《文风指南》。");
        sb.AppendLine();
        sb.AppendLine("## 当前作品");
        sb.AppendLine($"- 书名：《{book.Title}》");
        sb.AppendLine($"- 题材：{genre.Name}（{genre.Description}）");
        if (!string.IsNullOrWhiteSpace(book.Premise)) sb.AppendLine($"- 核心设定：{book.Premise}");
        sb.AppendLine($"- 题材写作要求：{genre.WritingGuidance}");
        sb.AppendLine();
        if (mergeExisting && !string.IsNullOrWhiteSpace(existingGuide))
        {
            sb.AppendLine("## 现有文风指南（融合优化）");
            sb.AppendLine("请在保留作者既有有效要求的基础上，融合本次样本的新发现；如新旧要求冲突，以本次样本与作者补充方向为准，并去除重复、笼统的条目。");
            sb.AppendLine(Truncate(existingGuide.Trim(), 3000));
            sb.AppendLine();
        }
        else
        {
            sb.AppendLine("## 训练方式");
            sb.AppendLine("本次为重新训练，请以新样本为主要依据重写文风指南，不要机械照搬旧版本。");
            sb.AppendLine();
        }
        if (!string.IsNullOrWhiteSpace(directives))
        {
            sb.AppendLine("## 作者补充方向");
            sb.AppendLine(directives.Trim());
            sb.AppendLine();
        }
        sb.AppendLine("## 输出要求");
        sb.AppendLine("- 只输出 Markdown，不要输出解释、前后缀或 ``` 代码围栏。");
        sb.AppendLine("- 第一行必须是 `# 文风指南`。");
        sb.AppendLine("- 篇幅控制在 1200-2200 中文字符，规则要具体、可检查、能直接指导写作。");
        sb.AppendLine("- 必须包含以下小节：");
        sb.AppendLine("  1. `## 一句话文风画像`");
        sb.AppendLine("  2. `## 叙述视角与人称`");
        sb.AppendLine("  3. `## 句式与节奏`");
        sb.AppendLine("  4. `## 用词偏好与修辞`");
        sb.AppendLine("  5. `## 对白风格`");
        sb.AppendLine("  6. `## 描写与氛围`");
        sb.AppendLine("  7. `## 情绪与张力`");
        sb.AppendLine("  8. `## 风格示例`（从样本摘 2-4 个短句，或据此写仿写示例并标明）");
        sb.AppendLine("  9. `## 禁止与避免`");
        sb.AppendLine("  10. `## 写作执行清单`（5-8 条具体可执行规则）");
        sb.AppendLine();
        sb.AppendLine("## 提炼原则");
        sb.AppendLine("- 结论必须来自样本的叙述方式、句式、用词、对白与场景处理，避免「文笔流畅」「画面感强」这类空泛评价。");
        sb.AppendLine("- 规则要写成写手能照做的动作，例如句长范围、段落长度、对白比例、修辞密度、视角边界、章末处理。");
        sb.AppendLine("- 引用样本只摘短句，不要大段复述原文；示例应帮助写手模仿其节奏与语气，而不是复制剧情。");
        sb.AppendLine("- 如果作者补充方向与样本不一致，在指南中明确以作者方向为准。");
        return sb.ToString();
    }

    public static string StyleTrainUserPrompt(string samples)
    {
        var sb = new StringBuilder();
        sb.AppendLine("以下是作者提供的文风训练样本，请提炼文风特征并输出《文风指南》：");
        sb.AppendLine();
        sb.AppendLine(samples);
        sb.AppendLine();
        sb.AppendLine("请直接输出《文风指南》Markdown，不要输出分析过程或额外说明。");
        return sb.ToString();
    }

    public static string DeconstructSystemPrompt(Book book, GenreConfig genre, string? referenceTitle, string? focus)
    {
        var sb = new StringBuilder();
        sb.AppendLine("你是长篇小说拆书师（BookDeconstructor）。请像资深编辑一样拆解作者提供的参考文本（或当前作品章节），提炼可迁移的结构、节奏、人物与写法。");
        sb.AppendLine();
        sb.AppendLine("## 作者当前作品（用于对照借鉴，不要把参考作品剧情写进当前作品）");
        sb.AppendLine($"- 书名：《{book.Title}》");
        sb.AppendLine($"- 题材：{genre.Name}（{genre.Description}）");
        if (!string.IsNullOrWhiteSpace(book.Premise)) sb.AppendLine($"- 核心设定：{book.Premise}");
        if (!string.IsNullOrWhiteSpace(referenceTitle)) sb.AppendLine($"- 参考作品：{referenceTitle.Trim()}");
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(focus))
        {
            sb.AppendLine("## 本次拆书重点");
            sb.AppendLine(focus.Trim());
            sb.AppendLine();
        }
        sb.AppendLine("## 输出要求");
        sb.AppendLine("- 只输出 Markdown，不要输出解释、前后缀或 ``` 代码围栏。");
        sb.AppendLine("- 第一行必须是 `# 拆书报告`。");
        sb.AppendLine("- 篇幅控制在 1800-3500 中文字符，结论具体、可核对，不做空泛评价。");
        sb.AppendLine("- 必须包含以下小节：");
        sb.AppendLine("  ## 一、作品概览（题材判定、核心卖点、叙事视角、主线一句话、目标读者）");
        sb.AppendLine("  ## 二、章节拆解（逐章表格：章节 / 核心事件 / 冲突 / 转折 / 信息释放 / 章末钩子 / 叙事功能）");
        sb.AppendLine("  ## 三、剧情结构与节拍（开局钩子、激励事件、上升冲突、高潮或转折、当前悬念、节拍密度）");
        sb.AppendLine("  ## 四、人物拆解（主要角色：欲望、缺陷、秘密、关系、叙事作用、成长弧线）");
        sb.AppendLine("  ## 五、伏笔与回收（已埋设、已回收、待验证，并注明文本依据）");
        sb.AppendLine("  ## 六、节奏与钩子（冲突密度、信息差、情绪曲线、章末钩子类型统计）");
        sb.AppendLine("  ## 七、可复用模板（3-5 个可迁移到作者当前作品的结构模板、桥段节拍或开篇/章末公式）");
        sb.AppendLine("  ## 八、可学习要点与避坑（具体写作建议，指出值得借鉴与需要避免的地方）");
        sb.AppendLine();
        sb.AppendLine("## 拆书原则");
        sb.AppendLine("- 只基于提供的文本分析，不编造文本中不存在的情节、人物或设定。");
        sb.AppendLine("- 如果只提供了部分章节或片段，请在报告开头注明「分析范围」，不要臆测后续剧情。");
        sb.AppendLine("- 短引用原文辅助说明即可，每处不超过 30 字，不要大段复述原文。");
        sb.AppendLine("- 拆解重点服务于作者当前作品的可迁移方法，而不是评价参考作品好坏。");
        return sb.ToString();
    }

    public static string DeconstructUserPrompt(string samples)
    {
        var sb = new StringBuilder();
        sb.AppendLine("以下是待拆解的文本样本，请输出《拆书报告》：");
        sb.AppendLine();
        sb.AppendLine(samples);
        sb.AppendLine();
        sb.AppendLine("请直接输出《拆书报告》Markdown，不要输出分析过程或额外说明。");
        return sb.ToString();
    }

    public static string WriterPrompt(
        Book book,
        GenreConfig genre,
        string outline,
        string memoryContext,
        string styleGuide,
        string bookRules,
        int chapterNumber,
        string? chapterTitle,
        string? previousChapterTail,
        string? userInstruction,
        long contextTokens = 0,
        string? deconstruction = null,
        string? existingChapter = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("你是长篇小说写手（Writer）。请写出下一章的完整正文。");
        sb.AppendLine();
        sb.AppendLine($"书名：《{book.Title}》  题材：{genre.Name}");
        sb.AppendLine($"正在写：第 {chapterNumber} 章{(string.IsNullOrWhiteSpace(chapterTitle) ? "" : "《" + chapterTitle + "》")}");
        sb.AppendLine($"目标字数：约 {book.EffectiveWordsPerChapter} 字（允许 ±15%）");
        sb.AppendLine($"全书规划：共 {book.EffectiveTargetChapterCount} 章，预计约 {book.TargetWordCount} 字");
        sb.AppendLine();
        sb.AppendLine("## 题材写作要求");
        sb.AppendLine(genre.WritingGuidance);
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(outline))
        {
            sb.AppendLine("## 大纲");
            sb.AppendLine(Fit(outline, 6000, contextTokens, 0.16));
            sb.AppendLine();
        }
        if (!string.IsNullOrWhiteSpace(memoryContext))
        {
            sb.AppendLine("## 长篇记忆（人物状态 / 弧线 / 伏笔 / 支线 / 时间线 / 前情摘要）");
            sb.AppendLine(Fit(memoryContext, 8000, contextTokens, 0.22));
            sb.AppendLine();
        }
        if (!string.IsNullOrWhiteSpace(previousChapterTail))
        {
            sb.AppendLine("## 上一章结尾");
            sb.AppendLine(Fit(previousChapterTail, 1500, contextTokens, 0.05));
            sb.AppendLine();
        }
        if (!string.IsNullOrWhiteSpace(styleGuide))
        {
            sb.AppendLine("## 文风指南");
            sb.AppendLine(Fit(styleGuide, 3000, contextTokens, 0.08));
            sb.AppendLine();
        }
        if (!string.IsNullOrWhiteSpace(deconstruction))
        {
            sb.AppendLine("## 拆书参考（借鉴结构、节奏与写法，不要照搬剧情）");
            sb.AppendLine(Fit(deconstruction, 3000, contextTokens, 0.08));
            sb.AppendLine();
        }
        if (!string.IsNullOrWhiteSpace(existingChapter))
        {
            sb.AppendLine("## 待重写章节原稿（按作者要求重写；可保留可取之处，不必逐字沿用）");
            sb.AppendLine(Fit(existingChapter, 6000, contextTokens, 0.12));
            sb.AppendLine();
        }
        if (!string.IsNullOrWhiteSpace(bookRules))
        {
            sb.AppendLine("## 本书规则（必须遵守）");
            sb.AppendLine(Fit(bookRules, 3000, contextTokens, 0.08));
            sb.AppendLine();
        }
        sb.AppendLine("## 硬性写作约束");
        sb.AppendLine("- 禁止使用「不是……而是……」「并非……而是……」句式。");
        sb.AppendLine("- 禁止使用破折号「——」。");
        sb.AppendLine("- 禁止出现镜头/画面/读者/旁白等元叙事词汇。");
        sb.AppendLine("- 禁止使用「综上所述」「值得注意的是」「显然」「不言而喻」等报告或说教用语。");
        sb.AppendLine("- 禁止「全场震惊」「众人皆惊」「倒吸一口凉气」等集体反应套话。");
        sb.AppendLine("- 禁止连续四句以上以「了」结尾。");
        sb.AppendLine("- 单段不超过 300 字，避免大段说明文。");
        sb.AppendLine("- 人物言行必须符合其性格与当前状态，不得凭空改变设定。");
        sb.AppendLine();
        sb.AppendLine("## 人物自生长约束");
        sb.AppendLine("- 台词必须体现人物各自的说话方式：语气、节奏、用词、句式与口癖，让读者不看名字也能分辨说话人。");
        sb.AppendLine("- 行为必须符合人物当前的行为模式与性格标签，面对同一情境不同人物应有不同反应。");
        sb.AppendLine("- 允许人物随剧情事件渐进变化（性格、说话方式、行为、关系、认知），但变化必须有触发事件与铺垫。");
        sb.AppendLine("- 禁止无依据的性格突变或立场反转；若前文记忆里记录了成长轨迹，本章应延续而非回退。");
        sb.AppendLine("- 只输出章节正文，不要输出标题、大纲、注释或任何解释。");
        if (!string.IsNullOrWhiteSpace(userInstruction))
        {
            sb.AppendLine();
            sb.AppendLine("## 作者补充要求");
            sb.AppendLine(userInstruction);
        }
        return sb.ToString();
    }

    public static string AuditorPrompt(
        Book book,
        GenreConfig genre,
        int chapterNumber,
        string content,
        string memoryContext,
        string bookRules,
        long contextTokens = 0)
    {
        var sb = new StringBuilder();
        sb.AppendLine("你是严格的小说审校官（Auditor）。请从以下维度审校本章，并只输出 JSON。");
        sb.AppendLine();
        sb.AppendLine($"书名：《{book.Title}》 题材：{genre.Name} 章节：第 {chapterNumber} 章");
        sb.AppendLine();
        sb.AppendLine("## 审校维度");
        sb.AppendLine("1. 情节推进与因果逻辑");
        sb.AppendLine("2. 人物动机与性格一致性");
        sb.AppendLine("3. 人物状态与前文记忆一致性");
        sb.AppendLine("4. 伏笔与支线处理");
        sb.AppendLine("5. 节奏与场景转换");
        sb.AppendLine("6. 对话自然度与信息量");
        sb.AppendLine("7. 描写密度与感官细节");
        sb.AppendLine("8. 章末钩子与读者期待");
        sb.AppendLine("9. 与大纲的偏离程度");
        sb.AppendLine("10. 敏感内容与价值观风险");
        sb.AppendLine("11. 人物说话方式辨识度（语气、节奏、用词、口癖是否区分人物）");
        sb.AppendLine("12. 人物行为模式一致性与成长是否有依据（变化需有触发事件与铺垫，不得无依据突变）");
        foreach (var dim in genre.AuditDimensions)
            sb.AppendLine($"- 题材专项：{dim}");
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(bookRules))
        {
            sb.AppendLine("## 本书规则");
            sb.AppendLine(Fit(bookRules, 2500, contextTokens, 0.06));
            sb.AppendLine();
        }
        if (!string.IsNullOrWhiteSpace(memoryContext))
        {
            sb.AppendLine("## 前文记忆");
            sb.AppendLine(Fit(memoryContext, 5000, contextTokens, 0.15));
            sb.AppendLine();
        }
        sb.AppendLine("## 待审章节正文");
        sb.AppendLine(Fit(content, 12000, contextTokens, 0.45));
        sb.AppendLine();
        sb.AppendLine("## 输出 JSON 结构");
        sb.AppendLine("""
        {
          "score": 0-100 的整数,
          "summary": "一句话总评",
          "issues": [
            {
              "dimension": "维度名称",
              "severity": "critical | major | minor | info",
              "description": "问题描述",
              "suggestion": "具体修改建议",
              "excerpt": "原文片段（可空）"
            }
          ]
        }
        """);
        sb.AppendLine(JsonOnlyInstruction);
        return sb.ToString();
    }

    public static string ReviserPrompt(
        Book book,
        GenreConfig genre,
        int chapterNumber,
        string content,
        string issuesText,
        RevisionMode mode,
        string bookRules,
        long contextTokens = 0,
        string? styleGuide = null,
        string? deconstruction = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("你是小说修订师（Reviser）。请根据审校意见修订本章正文。");
        sb.AppendLine();
        sb.AppendLine($"书名：《{book.Title}》 题材：{genre.Name} 章节：第 {chapterNumber} 章");
        sb.AppendLine($"修订模式：{ModeName(mode)}");
        sb.AppendLine();
        sb.AppendLine("## 修订模式说明");
        switch (mode)
        {
            case RevisionMode.SpotFix:
                sb.AppendLine("只修改被指出的问题句段，其余内容逐字保留。");
                break;
            case RevisionMode.Polish:
                sb.AppendLine("只做语言润色：不增删段落、不改人名、不新增情节。");
                break;
            default:
                sb.AppendLine("可重写问题段落，但必须保留原有情节事实、人物关系与章节目标。");
                break;
        }
        sb.AppendLine();
        sb.AppendLine("## 审校意见");
        sb.AppendLine(issuesText);
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(bookRules))
        {
            sb.AppendLine("## 本书规则");
            sb.AppendLine(Fit(bookRules, 2000, contextTokens, 0.05));
            sb.AppendLine();
        }
        if (!string.IsNullOrWhiteSpace(styleGuide))
        {
            sb.AppendLine("## 文风指南（修订时必须保持）");
            sb.AppendLine(Fit(styleGuide, 2500, contextTokens, 0.08));
            sb.AppendLine();
        }
        if (!string.IsNullOrWhiteSpace(deconstruction))
        {
            sb.AppendLine("## 拆书参考（修订时可借鉴结构与节奏，不要照搬剧情）");
            sb.AppendLine(Fit(deconstruction, 2000, contextTokens, 0.06));
            sb.AppendLine();
        }
        sb.AppendLine("## 原文");
        sb.AppendLine(Fit(content, 12000, contextTokens, 0.45));
        sb.AppendLine();
        sb.AppendLine("## 输出要求");
        sb.AppendLine("只输出修订后的完整章节正文，不要输出任何解释、标题或 Markdown 代码块标记。");
        return sb.ToString();
    }

    public static string MemoryExtractionPrompt(
        Book book,
        int chapterNumber,
        string chapterTitle,
        string content,
        string existingMemoryJson,
        long contextTokens = 0)
    {
        var sb = new StringBuilder();
        sb.AppendLine("你是长篇记忆管理员（MemoryAgent）。请从本章正文中抽取需要长期记忆的信息，并只输出 JSON。");
        sb.AppendLine();
        sb.AppendLine($"书名：《{book.Title}》 章节：第 {chapterNumber} 章《{chapterTitle}》");
        sb.AppendLine();
        sb.AppendLine("## 已有记忆（用于去重与更新）");
        sb.AppendLine(Fit(existingMemoryJson, 6000, contextTokens, 0.18));
        sb.AppendLine();
        sb.AppendLine("## 本章正文");
        sb.AppendLine(Fit(content, 12000, contextTokens, 0.45));
        sb.AppendLine();
        sb.AppendLine("## 人物自生长抽取要求");
        sb.AppendLine("- 只记录本章真实发生的、有剧情依据的人物变化；没有变化则 characterGrowth 输出空数组。");
        sb.AppendLine("- type 只能是 personality（性格）、speech（说话方式）、behavior（行为模式）、relationship（人物关系）、worldview（世界观认知）之一。");
        sb.AppendLine("- before/after 要具体可执行，evidence 引用或概括正文依据，trigger 写明触发事件。");
        sb.AppendLine();
        sb.AppendLine("## 输出 JSON 结构");
        sb.AppendLine("""
        {
          "summary": {
            "summary": "本章 100-200 字摘要",
            "keyEvents": ["关键事件"],
            "characters": ["出场人物名"],
            "foreshadowing": ["本章埋下或回收的伏笔"],
            "endingHook": "章末钩子"
          },
          "characterStates": [
            {
              "characterName": "人物名",
              "location": "所在位置",
              "physicalState": "身体状态",
              "mentalState": "心理状态",
              "powerLevel": "实力/能力",
              "possessions": "持有物",
              "relationships": "关系变化",
              "notes": "备注"
            }
          ],
          "arcMilestones": [
            {
              "characterName": "人物名",
              "event": "发生的事件",
              "change": "人物性格/认知/立场的变化"
            }
          ],
          "characterGrowth": [
            {
              "characterName": "人物名",
              "chapterNumber": 1,
              "type": "personality | speech | behavior | relationship | worldview",
              "before": "变化前的性格/说话方式/行为/关系/认知",
              "after": "变化后的状态",
              "evidence": "正文中的依据（引用或概括）",
              "trigger": "触发这一变化的事件",
              "importance": 1-5 的整数
            }
          ],
          "memories": [
            {
              "type": "plot | character | world | relationship | item | secret | other",
              "title": "记忆标题",
              "content": "记忆内容",
              "importance": "low | normal | high | critical",
              "characters": ["相关人物"],
              "tags": ["标签"]
            }
          ],
          "foreshadowing": [
            {
              "title": "伏笔标题",
              "description": "伏笔内容",
              "action": "plant | resolve | hint",
              "payoff": "回收方式（resolve 时填写）"
            }
          ],
          "subplots": [
            {
              "title": "支线标题",
              "description": "支线进展",
              "line": "A | B | C",
              "action": "start | advance | resolve",
              "characters": ["相关人物"]
            }
          ],
          "timeline": [
            {
              "time": "故事内时间",
              "title": "事件标题",
              "description": "事件描述",
              "location": "地点",
              "characters": ["相关人物"]
            }
          ]
        }
        """);
        sb.AppendLine(JsonOnlyInstruction);
        return sb.ToString();
    }

    public static string OutlinePrompt(Book book, GenreConfig genre, string premise)
    {
        var sb = new StringBuilder();
        sb.AppendLine("你是长篇小说架构师。请为下面的作品生成完整大纲（Markdown）。");
        sb.AppendLine($"书名：《{book.Title}》 题材：{genre.Name}");
        sb.AppendLine($"核心设定：{(string.IsNullOrWhiteSpace(premise) ? book.Premise : premise)}");
        sb.AppendLine($"目标章数：{book.EffectiveTargetChapterCount}，单章目标字数：{book.EffectiveWordsPerChapter}，全书预计字数：约 {book.TargetWordCount}");
        sb.AppendLine();
        sb.AppendLine("包含：一句话故事、核心冲突、主要人物、分卷规划、前十章细纲、伏笔与回收计划。");
        return sb.ToString();
    }

    public static string CharactersPrompt(Book book, GenreConfig genre, string outline, string request, long contextTokens = 0)
    {
        var sb = new StringBuilder();
        sb.AppendLine("你是人物设定师。请为本书设计人物设定（Markdown）。");
        sb.AppendLine($"书名：《{book.Title}》 题材：{genre.Name}");
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(outline))
        {
            sb.AppendLine("## 大纲");
            sb.AppendLine(Fit(outline, 5000, contextTokens, 0.35));
            sb.AppendLine();
        }
        sb.AppendLine("## 作者要求");
        sb.AppendLine(string.IsNullOrWhiteSpace(request) ? "设计主角、反派与 3-5 位关键配角。" : request);
        sb.AppendLine();
        sb.AppendLine("每个人物包含：姓名、身份、外貌描述、核心性格特质（3-5 个标签，含优点与缺陷）、动机、背景、说话方式（语气/节奏/用词/句式/口头禅/口癖/1-2 句示例台词）、行为模式（3-5 条典型反应与习惯）、人物关系、成长弧线方向（含可能的变化触发）。");
        sb.AppendLine("要求：人物之间要有明显区分度——不同人物面对同一情境的说话方式与行为选择应能一眼分辨。");
        return sb.ToString();
    }

    public static string WorldPrompt(Book book, GenreConfig genre, string outline, string request, long contextTokens = 0)
    {
        var sb = new StringBuilder();
        sb.AppendLine("你是世界观设定师。请为本书设计世界观设定（Markdown）。");
        sb.AppendLine($"书名：《{book.Title}》 题材：{genre.Name}");
        sb.AppendLine($"设定提示：{genre.WorldBuildingHints}");
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(outline))
        {
            sb.AppendLine("## 大纲");
            sb.AppendLine(Fit(outline, 5000, contextTokens, 0.35));
            sb.AppendLine();
        }
        sb.AppendLine("## 作者要求");
        sb.AppendLine(string.IsNullOrWhiteSpace(request) ? "补全世界观：地理、势力、规则、资源、禁忌与历史。" : request);
        return sb.ToString();
    }

    public static string ModeName(RevisionMode mode) => mode switch
    {
        RevisionMode.SpotFix => "点修（spot-fix）",
        RevisionMode.Polish => "润色（polish）",
        _ => "重写（rewrite）",
    };

    public static string Truncate(string? text, int maxChars)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (text.Length <= maxChars) return text;
        return text.Substring(0, maxChars) + "\n…（已截断）";
    }

    /// <summary>按模型上下文窗口的 token 预算裁剪片段；未提供窗口时退回固定字符上限。</summary>
    public static string Fit(string? text, int legacyMaxChars, long contextTokens, double share)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (contextTokens <= 0) return Truncate(text, legacyMaxChars);
        long budget = (long)Math.Floor(contextTokens * share);
        if (budget < 256) budget = 256;
        return TokenEstimator.TruncateToTokens(text, budget);
    }
}

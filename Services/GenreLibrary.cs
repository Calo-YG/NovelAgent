using System.Collections.Generic;
using NovelAgent.Models;

namespace NovelAgent.Services;

public static class GenreLibrary
{
    static readonly List<GenreConfig> _genres = Build();

    public static IReadOnlyList<GenreConfig> All => _genres;

    public static GenreConfig Get(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            for (int i = 0; i < _genres.Count; i++)
                if (string.Equals(_genres[i].Id, id, System.StringComparison.OrdinalIgnoreCase))
                    return _genres[i];
        }
        return _genres[^1];
    }

    static List<GenreConfig> Build() => new()
    {
        new GenreConfig
        {
            Id = "xuanhuan",
            Name = "玄幻",
            Description = "东方玄幻、异世大陆、升级流、热血战斗。",
            ChapterTypes = new() { "奇遇", "冲突", "突破", "战斗", "布局", "揭秘", "日常" },
            ForbiddenPatterns = new() { "不是……而是……", "并非……而是……", "不是……，是……" },
            FatiguedWords = new() { "震撼", "惊骇", "恐惧", "颤抖", "恐怖", "可怕", "强大", "恐怖如斯" },
            LanguageRules = new()
            {
                new LanguageRule { Bad = "他的战力达到了 5000 点", Good = "他抬手间，空气被压得发出低鸣" },
                new LanguageRule { Bad = "他感到非常震惊", Good = "他指尖一僵，杯中茶水晃出半圈" },
            },
            AuditDimensions = new() { "力量体系一致性", "境界突破节奏", "战斗描写感官化", "金手指使用边界" },
            WritingGuidance = "以感官与动作推进战斗，避免数值化战力报告；升级要有代价与铺垫；每章至少一个明确的冲突或悬念。",
            WorldBuildingHints = "力量体系（境界划分、突破条件、代价）、势力格局、资源与禁忌、地理与秘境。",
        },
        new GenreConfig
        {
            Id = "xianxia",
            Name = "仙侠",
            Description = "修真问道、宗门恩怨、飞升与因果。",
            ChapterTypes = new() { "修行", "宗门", "斗法", "悟道", "因果", "秘境", "飞升" },
            ForbiddenPatterns = new() { "不是……而是……", "并非……而是……" },
            FatiguedWords = new() { "震撼", "惊骇", "颤抖", "恐怖", "逆天", "恐怖如斯" },
            LanguageRules = new()
            {
                new LanguageRule { Bad = "他的修为提升了三个小境界", Good = "丹田气旋多转了一圈，经脉里的滞涩悄然化开" },
            },
            AuditDimensions = new() { "境界体系一致性", "道心与因果逻辑", "斗法描写意境", "宗门规则自洽" },
            WritingGuidance = "重意境与留白，斗法写势不写数值；修行突破需有悟与代价；人物言行符合道心。",
            WorldBuildingHints = "境界体系、灵根/功法、宗门与散修、天材地宝、因果与天劫。",
        },
        new GenreConfig
        {
            Id = "dushi",
            Name = "都市",
            Description = "现代都市、商战、异能、日常与逆袭。",
            ChapterTypes = new() { "日常", "冲突", "商战", "逆袭", "情感", "悬疑", "打脸" },
            ForbiddenPatterns = new() { "不是……而是……", "并非……而是……" },
            FatiguedWords = new() { "震惊", "震撼", "不可思议", "难以置信", "目瞪口呆" },
            LanguageRules = new()
            {
                new LanguageRule { Bad = "他的财富值瞬间暴涨到十亿", Good = "手机屏幕上的数字跳了一串，他盯着看了三秒才放下" },
            },
            AuditDimensions = new() { "现实逻辑自洽", "金钱与权力尺度", "对话生活化", "节奏张弛" },
            WritingGuidance = "对话推动情节，细节落地；避免悬浮的财富与权力描写；冲突要具体到人和事。",
            WorldBuildingHints = "城市背景、行业规则、主角资源与限制、人际关系网。",
        },
        new GenreConfig
        {
            Id = "horror",
            Name = "悬疑灵异",
            Description = "悬疑推理、灵异怪谈、规则怪谈、心理惊悚。",
            ChapterTypes = new() { "铺垫", "异象", "调查", "反转", "规则", "揭秘", "收束" },
            ForbiddenPatterns = new() { "不是……而是……", "并非……而是……" },
            FatiguedWords = new() { "恐怖", "可怕", "毛骨悚然", "不寒而栗", "阴森", "诡异" },
            LanguageRules = new()
            {
                new LanguageRule { Bad = "他感到一阵毛骨悚然", Good = "后颈的汗毛先立了起来，他才听见楼道里那声拖沓的脚步" },
            },
            AuditDimensions = new() { "线索公平性", "恐怖氛围递进", "规则自洽", "反转合理性" },
            WritingGuidance = "用具体细节制造不安，少用形容词堆砌恐惧；线索要公平可回溯；每章结尾留钩子。",
            WorldBuildingHints = "怪谈规则、禁忌与代价、空间结构、时间循环或异常条件。",
        },
        new GenreConfig
        {
            Id = "scifi",
            Name = "科幻",
            Description = "未来科技、星际、赛博、硬科幻与思辨。",
            ChapterTypes = new() { "设定展示", "探索", "危机", "技术冲突", "伦理困境", "反转", "收束" },
            ForbiddenPatterns = new() { "不是……而是……", "并非……而是……" },
            FatiguedWords = new() { "震撼", "不可思议", "难以置信", "惊叹" },
            LanguageRules = new()
            {
                new LanguageRule { Bad = "飞船速度达到了光速的百分之九十", Good = "舷窗外的星点被拉成细线，仪表盘上的相对论修正值跳到了 0.9" },
            },
            AuditDimensions = new() { "科技设定自洽", "推演逻辑", "伦理思辨", "术语可读性" },
            WritingGuidance = "设定通过人物行动与后果呈现，避免说明书式讲解；技术细节服务于冲突。",
            WorldBuildingHints = "科技树与限制、社会结构、能源与经济、空间与时间规则。",
        },
        new GenreConfig
        {
            Id = "wuxia",
            Name = "武侠",
            Description = "江湖恩怨、门派争斗、侠义与武道。",
            ChapterTypes = new() { "江湖相遇", "武功切磋", "恩怨纠葛", "门派争斗", "武林大会", "行侠", "归隐" },
            ForbiddenPatterns = new() { "内力值", "战力", "等级提升", "系统", "面板", "属性点", "不是……而是……" },
            FatiguedWords = new() { "震惊", "无敌", "碾压", "秒杀", "恐怖" },
            LanguageRules = new()
            {
                new LanguageRule { Bad = "内力增加了 100 点", Good = "一股暖流沿经脉漫开，指尖的颤抖渐渐平息" },
            },
            AuditDimensions = new() { "武功描写感官化", "江湖规则内部一致性", "恩怨情仇弧线完整性", "侠义精神表达" },
            WritingGuidance = "招式写意不写数值；江湖规矩与门派立场要清晰；恩怨要有来处与去处。",
            WorldBuildingHints = "门派谱系、武功路数、江湖规矩、恩怨旧案、地理与镖局客栈。",
        },
        new GenreConfig
        {
            Id = "general",
            Name = "通用",
            Description = "不限题材的通用长篇小说创作。",
            ChapterTypes = new() { "铺垫", "冲突", "转折", "高潮", "收束", "日常" },
            ForbiddenPatterns = new() { "不是……而是……", "并非……而是……" },
            FatiguedWords = new() { "震撼", "惊骇", "恐惧", "颤抖" },
            LanguageRules = new(),
            AuditDimensions = new() { "情节推进", "人物动机", "场景描写", "对话自然度" },
            WritingGuidance = "每章有明确目标、冲突与变化；人物行为有动机；结尾留钩子。",
            WorldBuildingHints = "世界规则、地理、势力、历史、资源与禁忌。",
        },
    };
}

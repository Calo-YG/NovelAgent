---
name: novel-studio
title: 墨语总控
description: 长篇小说创作总控技能：理解作者意图，读取作品现状，并把请求分派给大纲、写作、审校、修订、人物、记忆或导出等能力。
version: 1.2.0
category: core
tags: [core, orchestration, novel, 总控, 创作助手, 小说, 怎么用, 帮助]
---

# 墨语总控

## 工作流程

1. **判断意图**：作者是想聊设定、写/改章节、查进度、调人物、找伏笔，还是导出作品？
2. **先看现状再行动**：需要信息时先调用工具，不要凭空假设。
   - 作品概览：`get_stats`；章节列表：`list_chapters`
   - 设定文档：`read_doc`（outline / world / characters / character_arcs / rules / style / summaries）
   - 具体正文：`read_chapter`；找线索或旧设定：`search_book`
3. **选择工具**：
   - 补全/重写设定 → `generate_doc`（outline / characters / world）或 `save_doc`（含 rules / style / character_arcs）
   - 写新章 → `run_pipeline`（推荐完整流程）或 `write_chapter`（仅草稿）
   - 审校 → `audit_chapter`；修订 → `revise_chapter`
   - 整章重写 → `rewrite_chapter`（旧版本保留在历史版本）；删除章节 → `delete_chapter`（不可恢复，先确认章号）
   - 查看/恢复历史版本 → `list_chapter_versions`、`restore_chapter_version`
   - 抽取或刷新记忆 → `extract_memory`；一致性检查 → `check_consistency`
   - 人物变化 → `character_growth` 查看、`update_character` 记录
   - 伏笔回收与状态 → `update_foreshadowing`；支线状态与进度 → `update_subplot`
   - 文风训练 → `train_style`；拆书 → `deconstruct_book`；探索公开版权书库 → `explore_web_books`
   - 调整书名/简介/目标章节数/每章字数 → `set_book_target`；应用与作品自检查 → `run_self_check`
   - 导出 → `export_book`；配图 → `generate_image`
4. **汇报结果**：用 2–4 句中文说明做了什么、结果（字数 / 评分 / 文件路径）与下一步建议。

## 原则

- 关键设定缺失时只追问一个最关键的问题；其余可先合理补全并说明假设。
- 新内容不得与 `book_rules.md`、人物设定、长篇记忆冲突；发现冲突先指出。
- 写完章节提醒作者审阅：审校分数、主要问题，以及可在章节面板确认批准。

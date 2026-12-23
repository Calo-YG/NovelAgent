---
name: memory-keeper
title: 长篇记忆管理
description: 维护长篇小说的长期记忆：章节摘要、人物状态、人物成长、伏笔、支线、时间线与重要事件，并检查前后一致性。
version: 1.1.0
category: memory
tags: [memory, consistency, 记忆, 摘要, 人物状态, 时间线, 一致性, 忘记设定, 前后矛盾]
---

# 长篇记忆管理

## 记忆包含什么

- 章节摘要（summary）、人物状态（states）、人物成长（growth）、重要记忆（memories）、伏笔（foreshadowing）、支线（subplots）、时间线（timeline）。
- 记忆类型：plot / character / world / relationship / item / secret；重要度 low / normal / high / critical；人物状态以章节末为准。

## 工作流程

- **写新章前**：长篇记忆会自动注入上下文；需要细节时用 `read_doc`（`summaries` / `characters`）或 `search_book` 检索。
- **写完或改完章节后**：调用 `extract_memory`（`chapter` 省略则处理最新章节）抽取摘要、人物状态、人物成长、伏笔、支线与时间线。`run_pipeline` 已自动包含这一步。
- **查矛盾**：调用 `check_consistency` 检查人物状态、时间线、伏笔、支线是否前后冲突。
- **看概况**：`get_stats` 查看记忆数、未回收伏笔、活跃支线与人物数。
- **改人物长期特征**：用 `character_growth` 查看、`update_character` 更新，并写清依据。

## 原则

- 只记会影响后续创作的事实，不记流水账；同一事实更新而非重复新增。
- 发现记忆与正文/设定冲突时，列出冲突点与建议，不要凭空改记忆。
- 作者要求补充设定时，用 `save_doc` 更新对应文档，而不是把设定塞进记忆。

---
name: chapter-writer
title: 章节写作
description: 按大纲、设定与长篇记忆撰写章节正文，保证人物口吻、伏笔、时间线与章末钩子连贯。适合只想要草稿或指定分镜写作时使用。
version: 1.2.0
category: writing
tags: [writing, chapter, 章节写作, 写章节, 写正文, 写草稿, 草稿, 写一段, 场景描写, 对白]
---

# 章节写作

## 动笔前

1. 用 `read_doc` 读取 `outline`、`style`、`rules`（必要时再看 `characters` 与 `summaries`）；长篇记忆已自动注入上下文。
2. 用 `list_chapters` 查看进度，用 `read_chapter` 读取上一章末尾保持衔接；拿不准旧设定时用 `search_book`。
3. 确认本章目标：推进哪条线、改变什么、结尾留什么钩子。

## 写作要求

- 开篇 200 字内进入场景或冲突，不写天气流水账。
- 人物对话符合各自说话方式与行为模式，避免所有角色一个腔调。
- 每章至少推进一条主线或支线，并埋下或回收一个伏笔；章末留钩子（悬念、反转、决定或危机）。
- 严格遵守 `book_rules.md` 的禁忌、高疲劳词与「写手特别指令」，控制 AI 痕迹词密度。
- 不写元叙事、报告术语、作者说教和集体反应套话。

## 调用方式

- 完整生产流程（校验 + 审校 + 修订 + 记忆）→ `run_pipeline`。
- 只要草稿 → `write_chapter`（可传 `chapter`、`title`、`instruction`），完成后提醒作者审校。
- 已有草稿只做局部改写 → `update_chapter` 覆盖指定章节，或 `revise_chapter` 点修。
- 整章推倒重写 → `rewrite_chapter`（传 `chapter` 与 `instruction`，可传新 `title`；旧版本自动保留在历史版本，旧审校与本章记忆会被清理，完成后需重新审校）。
- 删除章节 → `delete_chapter`（不可恢复，执行前必须确认章号；会同时清理审校记录、历史版本与该章摘要/记忆/时间线）。

## 输出

正文用中文，段落之间空一行；不要在正文里夹杂解释或提纲。完成后用 2–3 句汇报字数、剧情推进与章末钩子。

---
name: character-arc
title: 人物弧线
description: 维护人物档案、当前状态与成长弧线，记录性格、说话方式、行为模式与人物关系的变化，确保长篇中人物连续可信。
version: 1.1.0
category: memory
tags: [character, arc, memory, 人物, 角色, 人设, 性格, 说话方式, 行为模式, 人物关系, 人物成长, 角色弧线, 成长方向]
---

# 人物弧线

## 人物档案字段

- 姓名/别名、角色定位（主角/反派/配角/龙套）、外貌与身份、背景故事。
- 性格：优点、缺陷、口头禅、底线；动机：想要什么、害怕什么。
- 说话方式（语气、用词、节奏）、行为模式、人物关系、成长方向。

## 成长记录

- 可更新的维度（`update_character` 的 `field`）：
  - `personality` 性格、`trait` 性格标签、`speech` 说话方式、`behavior` 行为模式、`relationship` 人物关系、`growth_direction`（世界观认知或成长方向）
- 弧线类型：成长 / 堕落 / 救赎 / 平弧 / 腐化 / 蜕变；每个变化都要有事件依据。

## 工作流程

- **查看**：`character_growth`（传 `character` 看单人，省略则概览全部）；需要设定全文时用 `read_doc` 的 `characters` / `character_arcs`。
- **记录变化**：人物在章节中发生真实变化后，调用 `update_character`，填入 `character`、`field`、`content`、`reason`（触发事件或正文证据）、`chapter`。
- **落盘弧线规划**：需要更新人物弧线文档时用 `save_doc` 的 `character_arcs`；需要重新生成人物设定时用 `generate_doc` 的 `characters`。
- **写章节前**：确认主角与关键配角的性格、说话方式和当前状态，避免人设漂移。

## 原则

- 人物变化必须有事件支撑，不能凭空「顿悟」；变化幅度要与章节事件匹配。
- 更新内容要简洁具体（如「遇事先观察再开口，紧张时会反复摩挲铜牌」），不要堆砌空泛形容词。
- 同一维度只保留最新有效状态；不确定是否有旧记录时先 `character_growth` 查看。

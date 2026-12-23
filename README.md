# 墨语 · Novel Studio（NovelAgent）

基于 **.NET 11 + AwAUI 0.3.3 + Pi.AI / Pi.Agent / Pi.NET** 的桌面端 AI 长篇小说创作工作台，面向百万字级别的长篇连载创作。

## 功能特性

- **多智能体协作**：架构师、写手、审校官、修订师、长篇记忆管理员组成完整流水线；支持确定性规则校验、结构化审校与自动修订。
- **多 Bot 会话**：每部作品可创建多个 Bot，各自拥有独立人设、职责与模型配置；支持工具调用卡片、思考过程、流式输出与取消。
- **百万字长篇记忆**：章节摘要、人物状态、人物成长弧线、伏笔、支线、时间线与关键记忆；自动注入写作与审校上下文，并提供一致性检查。
- **创作工具**：
  - 拆书：拆解章节、粘贴文本或公开版权网络书籍，生成 `deconstruction.md`，写手与修订师写作时自动参考。
  - 文风训练：按章节或参考文本训练文风指南，写入 `style_guide.md`，写作、修订与对话助手自动采用。
  - 探索网络书籍：搜索 Project Gutenberg 公开版权书库并抓取正文节选，作为文风训练与拆书参考。
  - 自检查：只读检查应用环境、模型配置、存储目录、技能、章节、设定与长篇记忆健康度。
- **资料库文档编辑**：大纲、世界观设定、人物设定、本书规则、文风指南、拆书报告均可直接编辑并自动保存。
- **作品管理**：多模型配置与连接测试、内置/自定义 Skill 管理、MCP 外部工具、章节历史版本与恢复、全书搜索、Markdown/TXT 导出、每日字数目标与写作统计、自定义作品保存根目录、深浅色主题。
- **Agent 工具集**：章节写作/审校/修订/重写/删除/版本恢复，设定生成与保存，人物成长，伏笔与支线更新，拆书、文风训练、自检查、公开书库探索等。

## 下载与运行

前往 [Releases](../../releases) 下载 **v1.1.0** 自包含包（均无需安装 .NET 运行时），每个平台提供便携单文件包与 **Native AOT** 包（体积更小、启动更快）：

| 平台 | 便携单文件包 | Native AOT 包 |
| --- | --- | --- |
| Windows x64 | `NovelAgent-win-x64-v1.1.0.zip` | `NovelAgent-win-x64-aot-v1.1.0.zip` |
| Windows ARM64 | `NovelAgent-win-arm64-v1.1.0.zip` | — |
| macOS Apple Silicon | `NovelAgent-macos-arm64-v1.1.0.zip` | `NovelAgent-macos-arm64-aot-v1.1.0.zip` |
| macOS Intel | `NovelAgent-macos-x64-v1.1.0.zip` | — |
| Linux x64 | `NovelAgent-linux-x64-v1.1.0.tar.gz` | `NovelAgent-linux-x64-aot-v1.1.0.tar.gz` |
| Linux ARM64 | `NovelAgent-linux-arm64-v1.1.0.tar.gz` | — |

> Native AOT 包名称后缀为 `-aot-`；macOS 的 AOT 包由 GitHub Actions 在 macOS 原生 runner 上构建。Windows/Linux 解压后运行 `NovelAgent.exe` / `NovelAgent`；macOS 解压得到 `NovelAgent.app`，双击运行（未签名，首次请右键 → 打开）。

Linux 桌面运行需要系统具备 X11 或 Wayland 图形环境（常见桌面发行版默认已带）。macOS 包未做 Apple 公证，若被 Gatekeeper 拦截，请在「系统设置 → 隐私与安全性」中允许，或执行 `xattr -dr com.apple.quarantine NovelAgent.app`。

首次启动后，在「设置」中配置模型提供方（OpenAI 兼容、Anthropic 或 Mock 离线模式）。API 密钥仅保存在本机用户目录，不会写入仓库。

用户数据默认保存于系统用户数据目录下的 `NovelAgent`（Windows 为 `%LOCALAPPDATA%\NovelAgent`，macOS/Linux 为 `~/.local/share/NovelAgent`；包含作品 `books/`、会话 `sessions/`、配置 `config.json`、统计 `stats.json`、自定义技能 `skills/`），可在「设置 → 作品存储」修改书本默认保存根目录。

## 从源码构建

环境要求：Windows、.NET SDK 11.0。

```powershell
dotnet build NovelAgent.csproj -c Release
dotnet run --project NovelAgent.csproj
```

运行自测与百万字全流程测试：

```powershell
dotnet bin\Release\net11.0\NovelAgent.dll --selftest
dotnet bin\Release\net11.0\NovelAgent.dll --fulltest
```

发布自包含单文件（支持 `win-x64` / `win-arm64` / `linux-x64` / `linux-arm64` / `osx-x64` / `osx-arm64`）：

```powershell
dotnet publish NovelAgent.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false `
  -o dist\NovelAgent-win-x64
```

发布 Native AOT（需在目标平台上构建；Windows 需安装 Visual Studio C++ 生成工具，Linux 需 `clang` 与 `zlib1g-dev`）：

```powershell
dotnet publish NovelAgent.csproj -c Release -r win-x64 `
  -p:PublishAot=true -p:DebugType=none -p:StripSymbols=true `
  -o dist\aot-win-x64
```

应用自身的 JSON 持久化通过 `Services/NovelJsonContext.cs`（System.Text.Json 源生成）实现 AOT 兼容；Pi.AI 内置模型目录仍使用反射 JSON，因此项目启用了 `JsonSerializerIsReflectionEnabledByDefault`（见 `NovelAgent.csproj`）。

使用 `scripts/package.py` 把发布输出打包为发布资产：

```powershell
python scripts/package.py --input dist\aot-win-x64 --rid win-x64 --version 1.1.0 --variant aot --out release
```

macOS 包为 `NovelAgent.app` 应用束（`Contents/MacOS/NovelAgent` + `Contents/MacOS/Skills` + `Info.plist`），Linux 包为保留可执行权限的 `tar.gz`。

## GitHub Actions 与发布

- `.github/workflows/ci.yml`：在 push / PR 时于 Windows、Linux、macOS 三个平台运行构建、自测（`--selftest`）、百万字全流程测试（`--fulltest`），并执行 Native AOT 冒烟构建与 AOT 自测。
- `.github/workflows/release.yml`：推送 `v*` 标签（或手动 `workflow_dispatch`）时构建全部平台便携包与 Native AOT 包，自动上传到 GitHub Release。
- AOT 构建仅在对应平台的原生 runner 上执行（Native AOT 需要本机链接器）；便携单文件包覆盖 Windows / Linux / macOS 的 x64 与 ARM64。

## 目录结构

| 路径 | 说明 |
| --- | --- |
| `Program.cs` / `MainPage.awaui` | 应用入口与主界面 |
| `Components/` | AwAUI 页面、面板与 `StudioState` 界面状态 |
| `Models/` | 作品、章节、长篇记忆、设置与工具模型 |
| `Services/` | 写作流水线、LLM 服务、存储、搜索、导出、拆书、文风训练、自检查、公开书库探索等 |
| `Skills/` | 内置写作技能（SKILL.md） |
| `Styles/app.css` | 浅色/深色主题与界面样式 |
| `SelfTest.cs` / `FullFlowTest.cs` | 无界面自测与百万字全流程测试 |
| `Services/NovelJsonContext.cs` | System.Text.Json 源生成上下文（Native AOT 兼容） |
| `.github/workflows/` | GitHub Actions：CI 测试与多平台发布 |
| `scripts/package.py` | 跨平台发布包打包脚本 |

## 说明

- 网络书籍探索仅访问 Project Gutenberg 公开版权书库，不抓取受版权保护的网站。
- 使用真实模型时，生成内容的准确性与合规性请由作者自行审核。

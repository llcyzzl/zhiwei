# AGENTS.md · 面向 AI 协作的开发约定

本文件是仓库入口约定。任何 AI 会话（Claude Code / Cursor / Codex / DSH 等）动代码前先读这里；人同样适用。

## 常用命令

```powershell
dotnet build zhiwei.slnx -c Release -warnaserror   # 编译，警告即错误
dotnet test  zhiwei.slnx -c Release                # 单元测试
.\scripts\check.ps1                                # restore + build + test
.\scripts\package.ps1                              # 单文件发布到 artifacts/
.\scripts\dev-run.ps1                              # 本地运行 App
```

开发要求 .NET 10 SDK；运行要求 .NET 10 Desktop Runtime。没有 SDK 时可用仓库内 `.tools/dotnet/dotnet.exe`（本机路径，不入库）。

## 架构红线

1. `Zhiwei.Core` 不得引用 WPF、`Zhiwei.Native` 或任何 UI 类型；Core 必须可在无桌面环境下单测。
2. 所有 P/Invoke、COM、剪贴板、UIA/IAccessible、全局钩子代码只能出现在 `Zhiwei.Native`；Core 通过接口使用。
3. 网络与持久化只在 `Zhiwei.Core`；UI 层不直接发 HTTP、不直接写文件。
4. 新增第三方依赖需要先写 `docs/00` 决策记录（ADR），能不加就不加。
5. 对外文案进 `Strings.resx`（后续引入）；错误码统一用 `ErrorCodes`，禁止散落字符串。
6. 敏感信息（Access Secret、Token、App Key）不得出现在源码、日志、fixture、截图、提交物；统一走 `ISecretStore`。

## 提交与验证

- 每个提交应能独立 `build + test` 通过；提交前向用户说明本次提交内容。
- 修 bug 先写失败测试；识别器、SSE 解析、预算这类纯逻辑必须有单测。
- 不提交 `bin/obj`、`.tools/`、`vendor/`、`artifacts/`。
- UI 改动附截图或说明；Windows 原生改动（`Native`）需在 PR/提交说明里标出风险点。

## 文档

- 产品与交互：`docs/01-产品与交互设计.md`
- 技术架构：`docs/02-技术架构与工程规范.md`
- 赛事与提交：`docs/03-赛事执行与路线图.md`
- 决策与访谈：`docs/00-决策记录与访谈提纲.md`

## 用户可见行为

- 浮条与面板**不抢焦点**；点击外部/`Esc` 关闭后焦点回到原窗口。
- 动作由用户触发才执行：链接/路径**点击才跳转或打开**；exe/脚本只定位不运行。
- 翻译结果必须标注引擎与是否离线；AI 生成内容必须标注。
- 不收集遥测；历史本地缓存，关闭程序即清（可在设置关闭）。

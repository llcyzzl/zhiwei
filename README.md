# 知微 zhiwei

> 有所问，即有所答。

Windows 11 上的轻量划词助手：在任意应用里选中一段文字，鼠标旁弹出不抢焦点的动作条，即可**打开链接 / 打开路径 / 搜索 / 词典翻译 / 问知乎**，全程不切窗口、不打断阅读。

![Platform](https://img.shields.io/badge/platform-Windows%2011%20x64-0078D4)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)
![License](https://img.shields.io/badge/license-MIT-3DA639)

## 简介

「知微」取「见微知著」的「知微」。它是轻量级的桌面助手，只关注一件事，把「复制 → 切窗口 → 粘贴 → 搜索 → 切回来」这一串动作压缩成一次简单的划词。

- 浮条**不抢焦点**：出现在光标旁，不打断你正在输入或阅读的窗口。
- 「问知乎」：基于知乎直答，**参考来源可点开、能追到具体回答与答主**，可追问、可对照，让每一次查询都能追溯。
- 链接与文件路径智能识别，快速打开。
- 轻量级翻译本地完成（提供进阶在线引擎）。
- 轻量单文件 exe；本地缓存关闭即清，不留下一丝垃圾。「轻轻的我走了，正如我轻轻的来~」

## 功能特性

| 能力 | 说明 | 状态 |
|---|---|---|
| 划词浮条 | 选中文字后光标旁出现动作条，不抢焦点 | 🚧 规划中 |
| 打开链接 | 选中 URL 出现「打开链接」，点击后用默认浏览器打开 | 🚧 规划中 |
| 打开路径 | 选中文件/目录路径出现「打开 / 在文件夹中显示」；exe、bat、脚本只定位 | 🚧 规划中 |
| 搜索 | 知乎内搜索 / 全网搜索 | 🚧 规划中 |
| 词典与翻译 | 本地离线词典优先，长句在线翻译并标注引擎 | 🚧 规划中 |
| 问知乎 | 直答流式回答 + 来源列表 + 追问 | 🚧 规划中 |
| 设置 | 知乎 Access Secret、引擎选择、历史开关、黑名单 | 🚧 规划中 |

> 当前版本 `0.1.0` 为工程骨架：解决方案分层、契约接口、单元测试与 CI 已就绪，功能自取词模块起逐项实现。

## 界面预览

暂无成品截图。交互示意与设计说明见 [`docs/01-产品与交互设计.md`](docs/01-产品与交互设计.md)。

## 环境要求

| 用途 | 要求 |
|---|---|
| 运行 | Windows 11 x64，[.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) |
| 构建 | [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) |
| 可选 | 知乎 [Access Secret](https://developer.zhihu.com/profile)（用于搜索与「问知乎」，不填也能用词典等本地能力） |

## 下载与运行

1. 从 Releases 下载 `zhiwei-0.1.0-win-x64.exe`（仓库公开后生效；本地构建产物在 `artifacts/`）。
2. 双击运行。首次启动如果没有 .NET 10 Desktop Runtime，Windows 会给出提示，按提示安装后重试。
3. 首次启动进入设置页，可选填入知乎 Access Secret（存 Windows 凭据管理器，不写入配置文件）。

> 发布物是 **framework-dependent 单文件 exe**（骨架实测 0.20MB；完整版含离线词典，体积以 Release 为准），不含 .NET 运行时，因此需要上面的 Desktop Runtime。

## 从源码构建

```powershell
# 还原 + 构建（把警告当作错误）
dotnet build zhiwei.slnx -c Release -warnaserror

# 单元测试
dotnet test zhiwei.slnx -c Release

# 单文件发布（产物在 artifacts/）
dotnet publish src/Zhiwei.App -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -o artifacts/
```

仓库提供了三个脚本（需要 .NET SDK 在 PATH 中）：

```powershell
.\scripts\check.ps1      # restore + build(warnaserror) + test
.\scripts\package.ps1    # 单文件发布到 artifacts/
.\scripts\dev-run.ps1    # 本地运行
```

## 使用说明

1. 在任意应用（Edge/Chrome、微信/QQ、记事本/Word、VS Code 等）中选中文字。
2. 光标旁出现浮条：链接/路径动作（存在时）→ 搜索 → 词典翻译 → 问知乎 → 设置/历史。
3. 点击动作打开面板；点击浮条外部或按 `Esc` 关闭。关闭后焦点回到原窗口。
4. 「问知乎」：来源列表与流式答案同屏，答案可追问、可复制为 Markdown。

## 配置

| 配置项 | 位置 / 方式 | 说明 |
|---|---|---|
| 知乎 Access Secret | 设置页 → 凭据管理器；开发时可用 `ZHIHU_ACCESS_SECRET` 环境变量 | 不会写入 `settings.json`、日志或提交物 |
| 用户设置 | `%LOCALAPPDATA%\zhiwei\settings.json` | 无密钥字段 |
| 缓存 / 历史 | `%LOCALAPPDATA%\zhiwei\cache\cache.db` | 程序关闭自动清空，异常残留下次启动清理 |

## 数据与隐私

- 选中的文字**只在用户触发动作时**离开本机；不后台上报、不做用户画像。
- 不包含任何遥测、崩溃上报或统计 SDK。
- 历史仅本地缓存，默认关闭即清；可在设置中改为不清理历史。
- 不读取剪贴板历史，只在本应用模拟复制取词时短暂使用，并恢复剪贴板全部原有格式。
- 发现安全问题请通过 Issue 或邮件私下联系，不要公开 PoC。

## 目录结构

```
zhiwei/
├── src/
│   ├── Zhiwei.App/        # WPF 界面与窗口编排（浮条、面板、设置、托盘）
│   ├── Zhiwei.Core/       # 纯逻辑：契约、识别器、翻译/知乎客户端、存储、预算
│   └── Zhiwei.Native/     # 唯一允许 P/Invoke / COM 的 Windows 原生层
├── tests/
│   └── Zhiwei.Core.Tests/ # 单元测试（识别器、SSE、预算、存储）
├── docs/                  # 设计文档：产品/技术/赛事/决策记录
├── scripts/               # check / package / dev-run
├── .github/workflows/     # GitHub Actions CI
├── AGENTS.md              # 面向 AI 协作与人的开发约定
└── zhiwei.slnx
```

## 开发

```powershell
dotnet build zhiwei.slnx -c Release -warnaserror
dotnet test zhiwei.slnx -c Release
```

- 分层红线：`Zhiwei.Core` 不引用 WPF / `Native`；所有 P/Invoke 与 COM 只在 `Zhiwei.Native`；网络与存储只在 Core。
- 提交前先说明提交内容；每个提交应能独立构建。
- CI（GitHub Actions）在每次 push 时执行 restore → build(warnaserror) → test。
- 设计文档：产品 [`docs/01`](docs/01-产品与交互设计.md)、技术 [`docs/02`](docs/02-技术架构与工程规范.md)、赛事 [`docs/03`](docs/03-赛事执行与路线图.md)、决策记录 [`docs/00`](docs/00-决策记录与访谈提纲.md)。

## 路线图

- [x] 工程骨架：分层解决方案、契约接口、单元测试、CI、单文件发布
- [ ] 取词：全局鼠标钩子 + UIA / IAccessible / 剪贴板三级回退
- [ ] 浮条窗口：NOACTIVATE 定位、点击执行、外部点击/Esc 隐藏
- [ ] 智能动作：链接/路径识别与执行边界
- [ ] 词典与翻译：离线词典 + 在线引擎 + 引擎标注
- [ ] 搜索与问知乎：Connectivity、来源、流式、追问
- [ ] 设置页、历史、托盘、开机自启（可选）
- [ ] `--mock` 模式、演示与提交材料

## 贡献

欢迎 Issue / PR：先开 Issue 说明场景或问题；PR 请保持小步、可构建、带测试；提交信息用中文或英文均可。使用 AI 协作请先读 [`AGENTS.md`](AGENTS.md)。

## 许可证

[MIT](LICENSE) © 2026 zhiwei contributors

## 开源与第三方声明

- 运行依赖：.NET 10 / WPF（Microsoft，MIT；由目标机自行安装的 Desktop Runtime 提供，不随发布包分发）。
- 开发/测试依赖：.NET SDK、xUnit.net（仅开发期使用，不随包分发）。
- 计划嵌入的数据：ECDICT 词典（MIT）——嵌入精简词库后，发布包会附带其版权与许可声明，并注明裁剪、字段修改。
- 在线翻译 / 搜索服务：受各自服务条款约束，不属于开源代码分发。
- 完整清单、署名义务与发布前合规检查见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

## 致谢

- 知乎开放平台（知乎直答、搜索 API）
- 词典数据：[ECDICT](https://github.com/skywind3000/ECDICT)（MIT）
- 以及所有在此项目之前探索过「划词」这一交互的同行。

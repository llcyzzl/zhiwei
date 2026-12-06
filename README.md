# 知微 zhiwei

**简体中文** · [English](https://github.com/llcyzzl/zhiwei/blob/main/README.en.md)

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
| 划词浮条 | 选中文字后光标旁出现动作条，不抢焦点 | ✅ 已完成 |
| 打开链接 | 选中 URL 出现「打开链接」，点击后用默认浏览器打开 | ✅ 已完成 |
| 打开路径 | 选中文件/目录路径出现「打开 / 在文件夹中显示」；exe、bat、脚本只定位 | ✅ 已完成 |
| 搜索 | 知乎内搜索 / 全网搜索 | ✅ 完成：面板内切换知乎 / 全网 |
| 词典与翻译 | 本地离线词典优先，长句在线翻译并标注引擎 | ✅ 已完成（ECDICT 离线词典 + MyMemory 在线翻译） |
| 问知乎 | 直答流式回答 + 来源列表 + 追问 | 部分完成：流式回答与来源 ✅，追问待做 |
| 设置 | 知乎 Access Secret、引擎选择、历史开关、黑名单 | 部分完成：Secret 录入与凭据存储 ✅，其余规划中 |
| 托盘与单实例 | 常驻系统托盘（左键开主窗口、右键菜单），二次启动唤醒已有实例 | ✅ 已完成 |

> 当前版本 `0.1.0`：划词 → 浮条 → 结果面板的完整链路已打通，知乎搜索、直答流式与在线翻译均完成真实接口联调；
> 知乎 Access Secret 可在设置页录入并存入 Windows 凭据管理器；追问、历史、IAccessible 回退仍在路线图中。

## 规划中的功能（未来版本）

> 以下功能**不在 v0.1 提交范围内**，已在路线图中排期，按版本逐步上线。实现前不会以演示/占位形式出现在界面里。

**v0.2（下一个功能版本）**

- **追问多轮**：在问知乎面板内基于已有回答继续追问，保留上下文与来源；
- **历史与收藏**：最近动作记录（本地磁盘缓存，**关闭程序自动清空**）、收藏常用回答；可开关、可一键清空、不导出、不上传（D-030）；
- **看山入口差异化**：看山作为品牌/轻陪伴入口（如深度模式或欢迎态），「问知乎」做直接快速提问，避免两个入口行为完全一致；
- **设置页扩展**：翻译引擎选择与开关、历史/缓存开关与清空、黑名单管理、开机自启；
- **取词兜底**：IAccessible 第二级回退，覆盖不支持 UI Automation 的旧应用；
- **离线翻译**：本地 NMT 模型按需下载，断网也能整句翻译；
- **多引擎翻译**：可选引擎与失败自动降级；
- **外观**：浅色/深色跟随系统（深色 token 已定义，尚未启用）。

**v0.3**

- 结果区富文本：表格、公式等复杂内容（评估 WebView2）；
- 动作插件化：用户自定义动作包；
- 知识库检索：个人文档/笔记接入。

**v1.0**

- 签名安装包与自动更新；
- Windows 10 兼容性验证；
- 可选匿名遥测（默认关闭）。

## 界面预览

<table>
<tr>
<td align="center"><img src="assets/screenshots/panel-dict.png" alt="词典卡：ECDICT 离线释义" width="380"><br><sub>词典卡（ECDICT 离线）</sub></td>
<td align="center"><img src="assets/screenshots/panel-translate.png" alt="在线翻译卡：MyMemory" width="380"><br><sub>在线翻译卡（MyMemory）</sub></td>
</tr>
<tr>
<td align="center"><img src="assets/screenshots/panel-search.png" alt="知乎搜索卡" width="380"><br><sub>知乎搜索卡（知乎 / 全网切换）</sub></td>
<td align="center"><img src="assets/screenshots/panel-ask.png" alt="问知乎直答卡" width="380"><br><sub>问知乎直答卡（流式 + 来源）</sub></td>
</tr>
</table>

设置页（Secret 存 Windows 凭据管理器）：

<img src="assets/screenshots/settings.png" alt="设置页" width="380">

> 词典/翻译为真实接口截图；搜索与问知乎截图为界面示意（联调时当日知乎额度受限，以示例数据渲染同一控件）。
> 本地也可用 `zhiwei.exe --panel-demo=translate|dict|search|ask` 预览（开发用参数）。

## 环境要求

| 用途 | 要求 |
|---|---|
| 运行 | Windows 11 x64，[.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) |
| 构建 | [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) |
| 可选 | 知乎 [Access Secret](https://developer.zhihu.com/profile)（用于搜索与「问知乎」，不填也能用词典等本地能力） |

## 下载与运行

1. 从 [Releases](https://github.com/llcyzzl/zhiwei/releases) 下载 `zhiwei-0.1.0-win-x64.exe`（仓库公开后生效；本地构建产物在 `artifacts/`，不入库）。
2. 双击运行。首次启动如果没有 .NET 10 Desktop Runtime，Windows 会给出提示，按提示安装后重试。
3. 首次启动进入设置页，可选填入知乎 Access Secret（存 Windows 凭据管理器，不写入配置文件）。

> 发布物是 **framework-dependent 单文件 exe**（当前实测 0.58MB；含离线词典与图标，体积以 Release 为准），不含 .NET 运行时，因此需要上面的 Desktop Runtime。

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
.\scripts\smoke-live.ps1 --search 固态电池   # 可选：真实知乎接口冒烟（需网络与 Secret）
```

## 使用说明

1. 在任意应用（Edge/Chrome、微信/QQ、记事本/Word、VS Code 等）中选中文字。
2. 光标旁出现浮条：链接/路径动作（存在时）→ 搜索 → 词典翻译 → 问知乎 → 设置/历史。
3. 点击动作打开面板；点击浮条外部或按 `Esc` 关闭。关闭后焦点回到原窗口。
4. 「问知乎」：来源列表与流式答案同屏，答案可复制为 Markdown（追问在后续版本加入）。

## 配置

| 配置项 | 位置 / 方式 | 说明 |
|---|---|---|
| 知乎 Access Secret | 设置页 → 凭据管理器；开发时可用 `ZHIHU_ACCESS_SECRET` 环境变量 | 不会写入 `settings.json`、日志或提交物 |
| 用户设置 | `%LOCALAPPDATA%\zhiwei\settings.json` | 无密钥字段 |
| 缓存 / 历史 | `%LOCALAPPDATA%\zhiwei\cache\cache.db` | 程序关闭自动清空，异常残留下次启动清理 |

## 数据与隐私

- 选中的文字**只在用户触发动作时**离开本机；不后台上报、不做用户画像。
- 不包含任何遥测、崩溃上报或统计 SDK。
- 历史仅本地缓存，程序关闭即自动清空；可在设置中关闭历史记录。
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

## 路线图

- [x] 工程骨架：分层解决方案、契约接口、单元测试、CI、单文件发布
- [x] 取词：全局鼠标钩子 + UIA TextPattern / 剪贴板回退（IAccessible 第二级待补）
- [x] 浮条窗口：NOACTIVATE 定位、点击执行、外部点击/Esc 隐藏
- [x] 智能动作：链接/路径识别与执行边界
- [x] 词典与翻译：ECDICT 离线词典 + MyMemory 在线引擎 + 引擎标注
- [x] 搜索与问知乎：知乎/全网搜索切换、直答流式、来源可点（追问待补）
- [x] 设置页（知乎 Secret 录入/验证/删除）、更多动作入口；历史、开机自启（可选）待做
- [x] 托盘常驻与单实例（左键开主窗口、右键菜单、二次启动唤醒）
- [ ] `--mock` 模式、演示与提交材料

## 贡献

欢迎 Issue / PR：先开 Issue 说明场景或问题；PR 请保持小步、可构建、带测试；提交信息用中文或英文均可。使用 AI 协作请先读 [`AGENTS.md`](https://github.com/llcyzzl/zhiwei/blob/main/AGENTS.md)。

## 许可证

[MIT](https://github.com/llcyzzl/zhiwei/blob/main/LICENSE) © 2026 zhiwei contributors

## 开源与第三方声明

- 运行依赖：.NET 10 / WPF（Microsoft，MIT；由目标机自行安装的 Desktop Runtime 提供，不随发布包分发）。
- 开发/测试依赖：.NET SDK、xUnit.net（仅开发期使用，不随包分发）。
- 计划嵌入的数据：ECDICT 词典（MIT）——嵌入精简词库后，发布包会附带其版权与许可声明，并注明裁剪、字段修改。
- 在线翻译 / 搜索服务：受各自服务条款约束，不属于开源代码分发。
- 完整清单、署名义务与发布前合规检查见 [THIRD-PARTY-NOTICES.md](https://github.com/llcyzzl/zhiwei/blob/main/THIRD-PARTY-NOTICES.md)。

## 致谢

- 知乎开放平台（知乎直答、搜索 API）
- 词典数据：[ECDICT](https://github.com/skywind3000/ECDICT)（MIT）
- 以及所有在此项目之前探索过「划词」这一交互的同行。

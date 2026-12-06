# 第三方组件与许可声明（THIRD-PARTY NOTICES）

本文件列出 zhiwei 使用的第三方组件、数据与服务，以及对应的许可与署名义务。
**新增依赖或嵌入数据时必须同步更新本文件**（并遵守 `AGENTS.md` 第 4 条：先写 `docs/00` 决策记录）。

> 当前版本：`0.1.0`（工程骨架）。骨架发布物不含第三方代码或数据；下表区分「当前」与「计划嵌入」。

## 1. 运行依赖（不随发布包分发）

| 组件 | 许可 | 说明 |
|---|---|---|
| .NET 10 / WPF / WindowsDesktop Runtime | MIT（[dotnet/runtime](https://github.com/dotnet/runtime)、[dotnet/wpf](https://github.com/dotnet/wpf)） | 目标机自行安装；发布物为 framework-dependent 单文件 exe，不打包运行时 |

## 2. 开发/测试依赖（不随发布包分发）

| 组件 | 许可 | 说明 |
|---|---|---|
| .NET 10 SDK | MIT | 构建工具 |
| xUnit.net | Apache-2.0 | 单元测试，仅开发期 |
| GitHub Actions runner | 由 GitHub 提供 | CI，仅开发期 |

## 3. 计划嵌入的数据 / 库（实现对应功能时更新本节）

| 组件 | 许可 | 随包义务 |
|---|---|---|
| ECDICT 词典数据（skywind3000/ECDICT） | MIT | 嵌入精简词库时：在发布包与「关于」页附 **MIT 版权声明 + 许可全文**（`notices/ECDICT-LICENSE.txt`，原文取自上游仓库，不自行改写）；注明「裁剪/字段变换」等修改 |
| OPUS-MT 翻译模型（如启用离线 NMT） | en→zh：Apache-2.0；zh→en：CC-BY-4.0 | Apache-2.0 附 NOTICE；CC-BY-4.0 署名 Helsinki-NLP 并给出许可链接、标明修改（量化/转换） |
| CTranslate2 / ONNX Runtime（如启用离线 NMT） | MIT | 附版权与许可声明 |
| WPF-UI 等 UI 库（如后续引入） | MIT | 附版权与许可声明；需先写 ADR |

> MIT 的义务是「保留版权声明与许可声明」，不是「必须开源你的代码」；CC-BY 的义务是「署名 + 标明修改」。两类义务都随**二进制发布物**生效，所以不能只写在源码仓库里。

> 词典数据说明：`tools/EcdictImport` 只负责把用户自行下载的 ECDICT `stardict.csv` 转换为精简 `dict.tsv`；**原始 CSV 与生成 TSV 均不入库**。发布成品若嵌入 `dict.tsv`，须按上表随包附 ECDICT 声明。

## 4. 在线服务（非开源代码，不随包分发）

| 服务 | 依据 | 注意 |
|---|---|---|
| 知乎开放平台（直答 / 搜索） | 知乎服务条款 | 使用用户的 Access Secret；Secret 不得进入源码、日志、截图、提交物 |
| MyMemory / DeepL / 百度翻译等（如启用） | 各自 API 服务条款 | 设置页标注引擎与数据去向；免费额度与商用限制以服务方为准 |

## 5. 参考但未复制代码的项目

调研阶段参考了以下开源项目的交互与实现思路，**当前仓库未复制其代码**；若后续复用，必须补充对应许可声明：

- [selection-hook](https://github.com/0xfullex/selection-hook)（MIT）
- [Pot / pot-desktop](https://github.com/pot-app/pot-desktop)（GPL-3.0，**不可直接复制进 MIT 项目**）
- [STranslate](https://github.com/ZGGSONG/STranslate)（MIT）

> 注意：GPL-3.0 代码不能并入 MIT 项目，只能参考思路；如需使用必须走 ADR 评估（或改为独立进程/独立许可）。

## 6. 发布前合规检查清单

- [ ] 发布包（exe/zip）旁附 `LICENSE` 与 `THIRD-PARTY-NOTICES.md`
- [ ] 嵌入的数据/模型有版权声明与许可全文（如 ECDICT）
- [ ] 有修改的数据/模型已注明「修改说明」
- [ ] 应用内「关于」页可查看第三方声明
- [ ] 设置页标注在线引擎名称与数据去向
- [ ] 仓库与提交物中无 Secret / Access Secret / App Key
- [ ] CI 的密钥扫描通过（`scripts/check-secrets.ps1`，待实现）

## 7. 维护规则

1. 新增 NuGet 包 / 嵌入数据 / 调用新服务 → 更新本文件对应小节。
2. 许可类型不明确时默认不使用（先问、先查上游 LICENSE）。
3. 本文件随每次 Release 更新，日期记录在文件底部。

---
最后更新：2026-12-06

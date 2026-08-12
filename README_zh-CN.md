# AppIconChanger

一个面向 Windows 10/11 的原生应用图标更换工具，强调先识别、可解释、先备份和可回滚。

[![原生构建与自测](https://github.com/luckyoneandlin0608-wq/AppIconChanger/actions/workflows/ci.yml/badge.svg)](https://github.com/luckyoneandlin0608-wq/AppIconChanger/actions/workflows/ci.yml)
[![代码许可：MIT](https://img.shields.io/badge/code-MIT-ec73b7.svg)](LICENSE)
[![平台](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-8d68db.svg)](docs/BUILDING.md)

[English](README.md) | [源码构建](docs/BUILDING.md) | [工程架构](docs/ARCHITECTURE.md) | [已知限制](KNOWN_LIMITATIONS.md)

> **项目状态：Beta。** 源码仓库已公开，原生桌面完整版是当前维护重点。项目暂时没有经过代码签名的稳定发行版；CI 产物和本地测试包都不应被描述为正式公开版本。

## 项目解决什么问题

Windows 并不存在统一的“应用图标文件”。桌面快捷方式、任务栏、Alt+Tab、托盘、Flutter 资源、Electron 安装目录和浏览器 PWA 可能读取完全不同的图标来源。

AppIconChanger 会先识别目标机制并显示预检查计划，再根据用户选择修改对应位置。遇到无法安全确定的目标时，工具应停止增强操作并解释原因，而不是强行改写系统目录。

## 主要能力

| 目标类型 | 支持级别 | 实际修改内容 |
| --- | --- | --- |
| 普通 `.lnk` 快捷方式 | 稳定路径 | 快捷方式 `IconLocation`，并发送图标缓存刷新通知 |
| 标准 Win32 EXE | 增强功能 | 备份后替换标准 Windows group icon 资源 |
| Flutter 桌面应用 | 增强功能 | 已识别的 `icon*.ico` 和 `icon*.png` 运行时资产 |
| Squirrel / Electron | 增强功能 | 当前 `app-*` 真实 EXE 和已识别的应用图标资产 |
| Chrome / Edge PWA | 支持 | PWA 专用图标源、MD5 元数据和快捷方式；不修改浏览器宿主 EXE |
| WSL / 系统启动器 | 仅快捷方式 | 只改 `.lnk`，不修改受保护的宿主程序 |
| MSIX / UWP / Store 应用 | 仅诊断 | 识别并解释，不写入 `WindowsApps` 或应用包 |

工具还提供：

- 通过 Windows Unicode Shell Link API 处理中文、日文、空格和较长路径；
- 展示类型、机制、风险、置信度、推荐项和禁用原因的预检查；
- 分类备份、最近/指定回滚和备份维护；
- 应用更新后的漂移检测，以及用户确认后的重新应用；
- 脱敏诊断、问题包、回归用例和跨设备现场证据；
- 支持 Per-Monitor-V2 DPI 的 WinForms 界面，并提供独立中文/英文模式；
- 明确的生产包边界：生产包不依赖 PowerShell，也不允许命令行宿主作为后台。

## 快速开始

### 构建环境

- Windows 10 或 Windows 11
- .NET Framework 4.8 运行时
- 编译需要 .NET Framework 4.8 Developer Pack
- Visual Studio Build Tools 或带 MSBuild 的 Visual Studio

克隆仓库后构建原生免安装包：

```bat
Build-Native.cmd
```

运行原生自测：

```bat
Builds\AppIconChanger-Native\AppIconChanger-SelfTest.exe -ReportPath "%TEMP%\AppIconChanger-SelfTest.json"
```

启动主程序：

```bat
Builds\AppIconChanger-Native\AppIconChanger.exe
```

构建当前用户安装器：

```bat
Build-Installer-Native.cmd
```

完整的清理、构建、文档检查和候选包命令见 [构建与测试](docs/BUILDING.md)。

## 推荐使用流程

1. 选择或拖入目标快捷方式 `.lnk`；也可以直接选择 EXE。
2. 选择 PNG、JPG 或真实 ICO 图片。
3. 点击“预检查”，确认工具识别出的类型、真实 EXE、备份位置和风险。
4. 普通需求优先只修改快捷方式。
5. 只有任务栏、Alt+Tab 或托盘仍显示旧图时，再明确勾选对应增强项。
6. 修改后重启目标应用；必要时取消固定并重新固定任务栏项目。

## 安全边界

默认操作只修改快捷方式图标。EXE 资源和运行时资产均为需要用户明确选择的增强操作。

本项目不会：

- 接管 `WindowsApps` 所有权；
- 绕过 Windows ACL 或代码签名检查；
- 修改受保护的系统 EXE 或共享浏览器宿主；
- 静默常驻监控并自动重写应用；
- 在修改第三方 EXE 后保留其原发布者 Authenticode 签名。

每条受支持的增强写入路径都必须有对应备份和回滚路径。测试第三方程序前，请先阅读 [已知限制](KNOWN_LIMITATIONS.md)。

## SmartScreen 与 Defender

当前测试二进制未签名，Windows SmartScreen 可能显示“未知发布者”。这只是信誉提示，不构成安全证明。

如果 Microsoft Defender 报告恶意软件或潜在有害应用，请不要关闭保护，也不要添加排除项。应保留检测名称、文件 SHA256、源码提交和安全情报版本，并按 [安全政策](SECURITY.md) 私下报告。

## 工程架构

生产应用基于原生 C# / .NET Framework 4.8：

- `NativeGui`：WinForms 界面和流程编排；
- `NativeCore`：目标识别、策略、备份、回滚、PWA、诊断和管理档案；
- `NativeSelfTest`：非交互回归测试和发布门禁；
- `NativeInstaller`：当前用户安装、覆盖升级、事务恢复和卸载；
- `NativeUpdater`：隔离执行本工具自身图标更新；
- `NativeBuildTools`：校验包边界、发布清单和哈希。

正式包不包含也不调用 PowerShell 后端。仓库根目录的 PowerShell 文件仅用于开发、迁移和历史验收。详细设计见 [工程架构](docs/ARCHITECTURE.md)。

## 当前发布状态

当前代码版本标识为 `0.3.2-beta-localization-v1`。

| 渠道 | 状态 | 说明 |
| --- | --- | --- |
| 源码 | 已公开 | 代码采用 MIT；品牌美术资产另有说明 |
| 原生桌面完整版 | 活跃 Beta | 功能最完整；公开二进制仍未完成受信任签名 |
| GitHub Release | 尚未发布 | 需要审阅候选包、哈希、自测证据和签名决策 |
| Microsoft Store / MSIX | 实验线已暂缓 | 本地安全模式可构建，但 Partner Center 身份与正式提交流程未完成 |

Store / MSIX 实验线已暂缓，并已移出默认 CI。其受限能力和未完成条件仍保留在 [Store 提交说明](STORE_SUBMISSION_zh-CN.md)，但不作为当前推荐发行路线。

完整桌面候选的机器可读门禁会输出 `ReleaseReady`、`ReadyToPublish`、`MissingEvidence` 和 `FieldEvidenceMissingDetails`。在签名、Windows 10/11、DPI、权限、SmartScreen/Defender 与 UAC 取消等现场证据没有补齐前，`ReadyToPublish` 必须保持 `false`。证据引用使用 `*-sha256=` 或 `https://`，不得使用 `placeholder` 等占位内容；可通过 `-AttachFieldEvidence` 附加证据，并按 `os|privilege|app|dpi|security` 分类审计。

## 文档索引

- [构建与测试](docs/BUILDING.md)
- [架构与安全不变量](docs/ARCHITECTURE.md)
- [发布流程](docs/RELEASING.md)
- [已知限制](KNOWN_LIMITATIONS.md)
- [完整验收矩阵](VALIDATION_zh-CN.md)
- [贡献指南](CONTRIBUTING.md)
- [安全政策](SECURITY.md)
- [使用支持](SUPPORT.md)

开发和验收脚本索引仍保留在 [完整验收矩阵](VALIDATION_zh-CN.md) 中，包括文档一致性、目标覆盖审计、问题包、回归和现场证据工具；它们不是普通用户的主流程。

## 参与贡献

欢迎提交可复现的问题和范围明确的 Pull Request。修改识别规则、写入路径、备份格式或生产包边界前，请先阅读 [贡献指南](CONTRIBUTING.md)。

## 许可证

源代码采用 [MIT License](LICENSE)。内置字体和品牌产品图标具有独立条款，详见 [第三方与资产说明](THIRD_PARTY_NOTICES.md)。

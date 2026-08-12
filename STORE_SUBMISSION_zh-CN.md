# AppIconChanger Microsoft Store / MSIX 发行说明

> **状态：实验线已暂缓。** 当前维护和开源重点是 GitHub 原生桌面完整版。本文保留已经完成的 Store 安全边界、构建证据和未来恢复工作所需条件；开发身份 MSIX 不得描述为可正式提交或公开分发。

## 当前实现

Store 版是与传统安装器并行的独立发行线，不覆盖旧 ZIP、GitHub Release 或已安装桌面版。

- 包类型：Windows Desktop MSIX，`packagedClassicApp` + `mediumIL`。
- 运行时：原生 C# / .NET Framework 4.8，不启动 PowerShell 后端。
- 包内容：主 GUI、DPI 配置、产品图标、UI 字体和字体授权。
- 排除内容：传统安装器、卸载器、Updater、SelfTest、PowerShell/CMD/VBS 脚本。
- 更新与卸载：由 Microsoft Store 管理。

## Store 安全模式

Microsoft Store 版不会请求管理员权限，也不会尝试绕过 ACL、WindowsApps 所有权、应用签名或系统保护。

允许：

- 用户目录中的普通 `.lnk` 快捷方式。
- 用户目录中的 Chrome/Edge PWA 图标源、MD5 和快捷方式。
- 上述目标的备份、诊断和回滚。
- EXE、运行时资产和其他应用包仍可识别并输出诊断，但不会修改。

阻断：

- Windows、WindowsApps、Program Files、ProgramData、公共桌面和公共开始菜单写入。
- 所有 EXE 图标资源修改和 EXE 备份回滚，包括用户目录中的未签名便携程序。
- Flutter、Electron、Squirrel、Qt、Java 等应用运行时图标资产写入和通用深度资源扫描。
- 所有 UAC / `runas` 路径。
- 修改 AppIconChanger 自身 EXE 图标。
- 修改其他 MSIX/UWP/Store 应用包。

## 本地测试构建

```powershell
.\Build-StoreMsix.ps1 -TrustTestCertificate
```

脚本会从 NuGet 官方源下载固定版本的 `Microsoft.Windows.SDK.BuildTools`，创建独立时间戳目录，生成并验证本地测试 MSIX。`-TrustTestCertificate` 只会把临时测试证书加入当前用户的 `TrustedPeople`，用于签名链测试；不会写入系统根证书库，也不保证包含全信任 EXE 的包能在当前策略下完成安装。该证书不能用于公开发布，也不应分发给其他用户。

也可用 `-SkipSigning` 生成带 Microsoft 规定特殊 OID 的 Windows 11 未签名开发包，再以 `Add-AppxPackage -AllowUnsigned` 测试。由于包包含 EXE，Windows 通常要求管理员身份安装；构建脚本不会自动申请该权限或更改开发者模式。

## Partner Center 提交前必需信息

1. 注册 Microsoft Partner Center 开发者账户并完成个人或组织身份验证。个人开发者加入计划目前免费，但实际可用账户类型和验证方式以注册页面为准。
2. 在 Partner Center 预留应用名称。
3. 从“产品标识管理”取得精确的 `Package/Identity/Name`、`Publisher` 和显示发布者名称。
4. 使用这些值重新构建：

```powershell
.\Build-StoreMsix.ps1 `
  -IdentityName '<Partner Center Package/Identity/Name>' `
  -Publisher '<Partner Center Publisher>' `
  -PublisherDisplayName '<Partner Center display publisher>' `
  -PackageVersion '0.3.4.0'
```

`partnerIdentityConfigured=true` 只表示已生成使用正式产品身份的候选构建。还必须补齐打包进程启动证据并通过 Partner Center 检查，`storeSubmissionReady` 才能由最终审计确认。Microsoft 在认证通过后会重新签名 Store 分发包，因此用户从 Store 安装时不会看到 GitHub 下载的“未知发布者”SmartScreen 页面。

## 尚不能自动完成的步骤

- Partner Center 账户身份验证。
- 应用名称预留与正式产品身份获取。
- Store listing、隐私声明、年龄分级和认证问卷。
- Microsoft 的自动/人工认证。

Microsoft Store 方案不能绕过开发者账户的身份验证要求；它解决的是可信分发、更新和最终包签名，不是匿名发布渠道。

## `runFullTrust` 说明

本项目使用原生 WinForms / .NET Framework 桌面进程，因此 MSIX 清单声明受限能力 `runFullTrust`，但进程仍以 `mediumIL` 运行，Store 版也不会请求 UAC。提交时需要在 Partner Center 对该能力的用途作出准确说明，并接受额外审核；本地成功构建 MSIX 不代表 Microsoft 已批准该能力。

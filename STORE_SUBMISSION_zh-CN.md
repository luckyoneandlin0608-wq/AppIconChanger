# AppIconChanger Microsoft Store / MSIX 发行说明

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
- 用户可写目录中的未签名便携 EXE；仅在预检查通过后修改。
- 上述目标的备份、诊断和回滚。

阻断：

- Windows、WindowsApps、Program Files、ProgramData、公共桌面和公共开始菜单写入。
- 带嵌入式数字签名的第三方 EXE 资源修改。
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

1. 注册 Microsoft Partner Center 开发者账户。
2. 在 Partner Center 预留应用名称。
3. 从“产品标识管理”取得精确的 `Package/Identity/Name`、`Publisher` 和显示发布者名称。
4. 使用这些值重新构建：

```powershell
.\Build-StoreMsix.ps1 `
  -IdentityName '<Partner Center Package/Identity/Name>' `
  -Publisher '<Partner Center Publisher>' `
  -PublisherDisplayName '<Partner Center display publisher>' `
  -PackageVersion '0.3.3.0'
```

`partnerIdentityConfigured=true` 只表示已生成使用正式产品身份的候选构建。还必须补齐打包进程启动证据并通过 Partner Center 检查，`storeSubmissionReady` 才能由最终审计确认。Microsoft 在认证通过后会重新签名 Store 分发包，因此用户从 Store 安装时不会看到 GitHub 下载的“未知发布者”SmartScreen 页面。

## 尚不能自动完成的步骤

- Partner Center 账户验证和费用。
- 应用名称预留与正式产品身份获取。
- Store listing、隐私声明、年龄分级和认证问卷。
- Microsoft 的自动/人工认证。

Microsoft Store 方案不能绕过开发者账户的身份验证要求；它解决的是可信分发、更新和最终包签名，不是匿名发布渠道。

# Microsoft Artifact Signing 发布签名

本工程为非 Store 的桌面版提供 Microsoft Artifact Signing（原 Trusted Signing）发布流水线。签名在 GitHub Actions 的 Windows runner 上完成，GitHub 通过 OIDC 获取短期 Azure 身份，不在仓库中保存 PFX、私钥或长期 Azure 客户端密码。

> 当前公开下载仍是未签名 beta。只有 `Artifact-signed release candidate` 工作流成功、四个生产 EXE 通过同一发布者证书校验，而且现场发布门禁通过后，才能把新产物标记为签名公开候选。

## 资格与边界

- 公开分发必须使用 Artifact Signing 的 `Public Trust` 证书配置文件；`Public Trust Test` 和 `Private Trust` 不会在普通 Windows 设备上提供同等公众信任。
- Public Trust 必须先完成 Azure 门户中的身份验证。根据 Microsoft 当前规则，组织适用于美国、加拿大、欧盟、英国、澳大利亚、新西兰、日本、韩国、新加坡、瑞士、挪威和以色列；个人开发者仍只适用于美国和加拿大。资格可能调整，应以 Microsoft 最新文档为准。
- 签名会让 Windows 显示已验证发布者，并为 SmartScreen 信誉提供稳定身份。新签名本身不保证所有设备立即不再提示，信誉仍需随正常分发积累。
- Artifact Signing 证书有效期很短，因此流水线强制加入 RFC 3161 时间戳。不得删除时间戳步骤。
- 正式签名后不得再修改 EXE 图标资源；任何二进制改写都会让签名失效。签名版会继续禁用“本工具图标”写入。

Microsoft 参考：

- [Artifact Signing 概览](https://learn.microsoft.com/azure/artifact-signing/overview)
- [创建账户、身份验证和证书配置文件](https://learn.microsoft.com/azure/artifact-signing/quickstart)
- [Public Trust 与 Private Trust](https://learn.microsoft.com/azure/artifact-signing/concept-trust-models)
- [GitHub Artifact Signing Action](https://github.com/Azure/artifact-signing-action)

## 1. 配置 Azure

1. 准备 Microsoft Entra tenant 和 Azure subscription。
2. 注册 `Microsoft.CodeSigning` 资源提供程序。
3. 在受支持区域创建 Artifact Signing account。
4. 在 Azure 门户完成 Public identity validation。身份验证只能在门户中完成，不能由本仓库自动代办。
5. 创建 `Public Trust` certificate profile。
6. 创建专用于 GitHub Actions 的 Microsoft Entra app registration 或 user-assigned managed identity。
7. 只在目标 certificate profile 范围内给该身份授予 `Artifact Signing Certificate Profile Signer` 角色，不授予 Owner 或 Contributor。

## 2. 配置 GitHub OIDC

在 Entra 应用或托管身份中创建 federated credential：

```text
Issuer: https://token.actions.githubusercontent.com
Subject: repo:luckyoneandlin0608-wq/AppIconChanger:environment:artifact-signing
Audience: api://AzureADTokenExchange
```

在 GitHub 仓库 `Settings > Environments` 新建 `artifact-signing` environment。该环境和工作流都只允许从 `main` 分支执行；建议再启用 required reviewer，防止未经人工确认的签名任务运行。

在该 environment 中添加 Secrets：

```text
AZURE_CLIENT_ID
AZURE_TENANT_ID
AZURE_SUBSCRIPTION_ID
```

添加 Variables：

```text
ARTIFACT_SIGNING_ENDPOINT   例如 https://jpe.codesigning.azure.net/
ARTIFACT_SIGNING_ACCOUNT    Artifact Signing account 名称
ARTIFACT_SIGNING_PROFILE    Public Trust certificate profile 名称
```

这些值只描述身份和签名资源；仓库不需要也不应保存 PFX、私钥、PFX 密码或 `AZURE_CLIENT_SECRET`。

## 3. 手动生成签名候选

1. 打开仓库 `Actions`。
2. 选择 `Artifact-signed release candidate`。
3. 点击 `Run workflow`，输入只包含字母、数字、点、下划线或连字符的版本号。
4. environment reviewer 审批后，等待构建、签名和验证完成。
5. 下载 `AppIconChanger-artifact-signed-<run number>` Actions artifact。

工作流固定执行：

1. 从当前提交构建三个未签名原生 EXE。
2. 使用 Artifact Signing 签名主程序、SelfTest 和 Updater。
3. 从已签名载荷生成安装器，使安装后的三个 EXE 保持签名。
4. 签名 `AppIconChangerSetup.exe`；安装时复制出的卸载器继承同一已签名字节。
5. 用 PowerShell Authenticode API 和 `SignTool verify /pa /all /v` 双重验证四个 EXE，并要求证书 thumbprint 一致。
6. 生成三个时间戳 ZIP、release manifest、签名校验 JSON 和 self-test JSON。

工作流不会自动创建 GitHub Release，也不会覆盖旧 ZIP 或旧 tag。只有人工检查通过后，才单独发布新版本。

## 4. 验证结果

下载并解压产物后，可再次运行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-AppIconChangerSignatures.ps1 `
  -PackageRoot .\AppIconChanger `
  -InstallerPath .\AppIconChangerSetup.exe `
  -RequireInstaller `
  -RequireSignTool `
  -ReportPath .\signature-verification.json
```

以下任一情况都必须阻止发布：

- 某个 EXE 没有有效 Authenticode 签名。
- 四个 EXE 的证书 thumbprint 不一致。
- SignTool 链验证或 RFC 3161 时间戳验证失败。
- release manifest 没有 `Authenticode.AppliedDuringBuild=true`。
- 自检、现场证据、安装生命周期或包哈希门禁仍未通过。

## 传统证书备用路径

已有 OV/EV 代码签名证书时，仍可使用 `Build-Release-Signed.cmd`。传统证书和 Artifact Signing 的产物必须分别构建，不能先用一个证书签名再用另一个证书覆盖。传统配置见 [SIGNING_zh-CN.md](SIGNING_zh-CN.md)。

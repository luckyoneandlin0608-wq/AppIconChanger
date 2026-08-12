# AppIconChanger 传统 Authenticode 签名

这是本机 OV/EV 证书库或硬件令牌的备用路径。推荐的 GitHub OIDC + Microsoft Artifact Signing 流程见 [ARTIFACT_SIGNING_zh-CN.md](ARTIFACT_SIGNING_zh-CN.md)。两条路径都会签署三个程序 EXE 和安装器，并使用同一发布者证书完成验证。

公开发布候选使用受公众信任的 OV 代码签名证书、Windows SDK `SignTool.exe`、SHA-256 文件摘要和 RFC 3161 时间戳。默认构建仍可生成未签名内测包，但发布清单会明确记录 `AppliedDuringBuild=false`，并把签名列为缺失证据。

## 准备

1. 向可信 CA 申请组织验证（OV）代码签名证书，完成组织或个人身份验证。
2. 按 CA 指引把证书及私钥安装到 `CurrentUser\My`，或连接证书硬件令牌。私钥不得导入源码仓库。
3. 安装 Windows 10/11 SDK 的 Signing Tools，确认存在 `signtool.exe`。
4. 获取证书 SHA-1 thumbprint 和 CA 提供的 RFC 3161 时间戳 URL。

本工程默认不接受 PFX 路径或密码参数，避免把私钥密码写入命令历史、构建日志或仓库。证书在本机证书库、硬件令牌或 CA 提供的受控签名环境中使用。

## 构建正式签名候选

在 Developer Command Prompt 或普通 `cmd.exe` 中设置当前进程的环境变量：

```cmd
set APPICONCHANGER_SIGNING_THUMBPRINT=不带空格的证书SHA1指纹
set APPICONCHANGER_TIMESTAMP_URL=https://CA提供的RFC3161时间戳地址
Build-Release-Signed.cmd ".\Builds\SignedRelease" 0.3.0
```

可选变量：

```cmd
set APPICONCHANGER_SIGNING_STORE=CurrentUser
set APPICONCHANGER_SIGNTOOL_PATH=C:\Program Files (x86)\Windows Kits\10\bin\<version>\x64\signtool.exe
```

若证书安装在计算机证书库，把 store 设置为 `LocalMachine`。这通常需要管理员权限。脚本会自动加入 SignTool 的 `/sm` 参数。

构建顺序固定为：编译三个原生 EXE -> 签名并验证三个 EXE -> 打包安装载荷 -> 编译安装器 -> 签名并验证安装器 -> 生成 ZIP 和发布清单。证书不存在、私钥不可用、时间戳失败或 `signtool verify /pa /all /v` 失败时，构建立刻终止。

## 独立验证

```cmd
signtool verify /pa /all /v AppIconChanger.exe
signtool verify /pa /all /v AppIconChanger-SelfTest.exe
signtool verify /pa /all /v AppIconChanger-Updater.exe
signtool verify /pa /all /v AppIconChangerSetup.exe
```

也可在文件属性的“数字签名”页核对发布者、摘要算法和时间戳。发布清单中的 `Authenticode.AppliedDuringBuild` 必须为 `true`；这不替代对包内 EXE 的实际签名验证。

## 不可混用的功能

签名完成后，任何 EXE 资源改写都会让 Authenticode 失效。因此正式签名版会禁用“本工具图标”，Updater 也会在写入前再次拒绝签名目标。产品图标应在签名前确定；发布后只能修改快捷方式 `IconLocation`，不能修改签名 EXE 本体。

本项目证书只能用于 AppIconChanger 自己的发布文件。不得用本项目证书重新签名被用户修改的第三方应用 EXE。

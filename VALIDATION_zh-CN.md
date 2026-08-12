# AppIconChanger 稳定验收清单

当前验收目标：`0.3.2-beta-localization-v1`

这个清单用于决定源码是否可以进入“重新打包 / 分享 / 安装包”阶段。验收通过前，不更新冻结分享包。

## 自动验收

运行：

```cmd
AppIconChanger-SelfTest.cmd
```

该入口只调用原生 MSBuild 和 `AppIconChanger-SelfTest.exe`；若原生包尚未构建，会先运行 `Build-Native.cmd`。也可以直接运行已构建或已安装的自测程序：

```cmd
.\Builds\AppIconChanger-Native\AppIconChanger-SelfTest.exe
```

自动验收覆盖：

- 原生 C# Core、GUI、更新器和安装器构建检查。
- 兼容目录必须覆盖稳定、有限支持、实验和只诊断类型；受保护系统 EXE 与 MSIX/UWP 的 `CanTrack` / `CanReapply` 必须保持禁用。
- 管理档案持久化、EXE/快捷方式/资产漂移检测和安全重应用必须通过临时目录自测；自测不得留下用户级管理档案或常驻后台组件。
- GUI 成功应用后自动登记管理档案；启动扫描只提示，不修改文件；`停止管理` 不得删除长期 Icons、备份或目标应用文件。
- 原生 GUI self-test。
- GUI self-test 必须分别以 `--language=zh-CN` 和 `--language=en-US` 运行；关键标题、按钮、选项、Tooltip、状态和错误弹窗不得残留并排双语分隔文本。
- 安装器生命周期必须验证：首次英文安装写入语言设置、无语言参数覆盖升级沿用原设置、显式中文升级完成切换；语言切换后开始菜单不得同时遗留中英文自检或卸载快捷方式。
- 原生后端边界：self-test 报告和 release manifest 必须记录 `RuntimeBackend=native-csharp`、`CoreRuntime=NativeCore`、`PowerShellBackendAllowed=false`、`PowerShellRequired=false`；release manifest 还必须记录 `NativeRuntimeBoundaryVerified=true`、`ReleaseZipBoundaryVerified=true`、`ProductionPackageBoundaryVerified=true` 和机器可读的 `RuntimeBoundary`，其中 `ProductionPackageScriptEntriesAllowed=false`、`ShellHostChildProcessesAllowed=false`，并列出 `ForbiddenBackendHosts`、`AllowedProductionChildProcessExecutables` 与 `AllowedProductionChildProcessLedger`。
- Authenticode 发布门禁：公开候选必须由传统 `Build-Release-Signed.cmd` 或手动 `Artifact-signed release candidate` 工作流生成；release manifest 的 `Authenticode.AppliedDuringBuild` 必须为 `true`，自检还必须确认 `AppIconChanger.exe`、`AppIconChanger-SelfTest.exe`、`AppIconChanger-Updater.exe` 和 `AppIconChangerSetup.exe` 都具有有效且相同证书的签名。云签名还必须通过 `Test-AppIconChangerSignatures.ps1` 与 SignTool 双重验证。只修改清单字段不能通过，未签名时 `AuthenticodeValidated=false` 且 `ReadyToPublish=false`。
- 无 PowerShell 环境边界：报告必须记录 `PowerShellRequired=false`；EXE 包和安装器包不得包含 `.ps1/.psm1/.psd1/.cmd/.bat/.vbs` 脚本入口，也不得包含 PowerShell 后台调用。
- 无 shell 后台边界：生产运行源码不得直接启动 `cmd.exe`、`powershell.exe` 或 `pwsh.exe`，也不得先保存为变量再交给 `ProcessStartInfo` / `Process.Start` 作为后台执行器；安装器卸载收尾和自身图标更新清理必须走原生 helper。
- 生产包边界：`AppIconChanger-SelfTest.exe` 必须通过 `Production package boundary / 生产包边界`，确认当前运行目录包含三个原生入口和产品资源，且不包含 `.ps1`、`.cmd`、`.bat`、`.vbs`、`.pdb`、`.dll`、`bin` 或 `obj`。
- 无 shell-host 子进程边界：`AppIconChanger-SelfTest.exe` 必须通过 `PowerShell-free native launch / 无 PowerShell 环境启动`，并写入 `PowerShellChildProcessGuardPassed=true` 和 `ShellHostChildProcessGuardPassed=true`，证明主 GUI 在临时剥离 PowerShell PATH 与 `PSModulePath` 后仍能完成 `AppIconChanger.exe -SelfTest`，且测试期间没有出现 `cmd.exe`、`powershell.exe`、`pwsh.exe` 或 `powershell_ise.exe` 后代进程。
- 真实设备兼容性必须分别覆盖 Windows 10 和 Windows 11；PowerShell 5.1、PowerShell 7 以及完全不可用的 PowerShell 环境都不应改变生产功能，因为它们不是运行依赖。
- 基础 `.lnk` 换图标。
- 统一识别层：普通 `.lnk`、直接 EXE、WSL / system launcher、Flutter-like、Squirrel-like、Chrome PWA-like、Edge PWA-like。
- 统一识别结果必须包含 `MechanismRule`、`MechanismStableStrategy`、`MechanismDisabledReason`、`MechanismRollback`、`MechanismUpdateRisk`、`SignatureStatus`、`SignerSubject`、`OperationRisk` 和 `ExpectedSignatureImpact`，用于说明识别特征、推荐策略、签名影响、禁用原因、回滚路径和更新风险。
- WSL / system launcher 自动禁用 EXE 资源和运行时资产写入。
- 直接选择 `wsl.exe`、`cmd.exe`、`powershell.exe` 等 Windows 系统 EXE 时识别为 `protected-system-exe`，只诊断并拒绝 patch；`explorer.exe shell:AppsFolder\...` 这类 Store / UWP / MSIX 快捷方式必须识别为 `msix-uwp`，默认禁用快捷方式、EXE、运行时资产和视觉资产写入，只输出诊断与风险解释；从原 `.lnk` 回滚时，旧版系统目录事故备份会由原生 Core 迁移成 shortcut-only 备份，只重建带旧 `IconLocation` 的 `.lnk`，不复制也不写回系统 EXE；重复迁移必须幂等。
- Chrome PWA-like 自动禁用浏览器宿主 EXE 写入。
- 伪装 `.ico` 和损坏 `.png` 的错误提示。
- 高级预检查；空目标只能给出输入提示，不能误报 MSIX/UWP。有效签名 EXE 必须显示签名者并将操作风险提升为 `elevated`。
- EXE 图标资源修改。
- EXE 同目录 `.ico` 运行时资产替换。
- 备份列表。
- 备份类型字段和筛选。
- 备份清理预览。
- 备份清理实际删除，默认保留最新备份。
- 诊断导出。
- 问题包导出后必须重新打开校验五个必要条目、计算 SHA256，并保存最近导出回执。
- 发布就绪 JSON 顶层字段：`ReleaseReady`、`ReadyToPublish`、`InstallerValidated`、`SourcePackageValidated`、`ReleaseManifestValidated`、`RegressionCasesValidated`、`FieldEvidenceReady`、`NextActions`、`MissingEvidence`、`FieldEvidenceMissingDetails`。`FieldEvidenceMissingDetails` 必须按 `os`、`app`、`dpi`、`privilege`、`security` 直接列出仍缺的现场证据 ID，方便跨设备内测人员逐项补证据。release manifest 在没有真实设备现场证据时也必须保守写入 `ReleaseReady=false`、`ReadyToPublish=false` 和 `MissingEvidence`，并在 `FieldEvidenceRequirements` 中机器可读列出 Windows 10/11、六类真实应用、100/125/150/200 DPI、普通/管理员权限、SmartScreen/Defender 与 UAC 取消矩阵。
- 即使本机用例全部通过，只要 `MissingEvidence` 非空，`ReadyToPublish` 就必须为 `false`；不得把“本机通过”误报为“可以发布”。
- 目标覆盖审计：`Test-AppIconChangerGoalCoverage.cmd` 能检查 P0-P9 / G-xxx 目标和源码、文档、验收、发布门禁证据锚点，并明确现场证据仍需人工补齐。
- 源码开发审计入口保留迁移期名称：`Test-AppIconChangerFieldEvidence.cmd`、`Test-AppIconChangerFieldEvidence`、`Merge-AppIconChangerFieldReports.cmd`、`Test-AppIconChangerReleaseReadiness.cmd`、`New-AppIconChangerFieldTestReport.exe`。相关证据策略字段包括 `EvidencePolicy`、`http/https` 脱敏边界、`Field evidence gate`、`RunOptions`、`ReproCommands`、`IssueSummaryUsed`、`IssueSummarySchema`、`PrimaryFinding` 和 `PrimaryFindingId`；这些名称用于测试和文档一致性，不代表安装版依赖旧脚本后台。
- GUI `复制完整日志` 能生成包含版本、识别结果和完整日志正文的文本；每条日志带时间与操作 ID，导出头明确当前识别结果只是 `CurrentContextAtExport` 快照。
- GUI 失败弹窗包含执行步骤、失败对象、是否管理员、识别结果、失败原因、失败分类 ID 和建议下一步；失败分类 ID 与问题包、回归用例必须来自同一套原生失败分类器。
- 主程序启动、安装器和自身图标更新器的致命错误弹窗必须使用当前所选语言的结构化摘要，原始堆栈只写入 stderr 或故障日志。
- 原生失败分类器：受保护宿主、权限、任务栏缓存、无标准 EXE 图标资源、文件占用、图片无效和路径失效。
- 问题包必须包含 `failure-summary.json`、`regression-case.json` 和 `recent-log.txt`，并声明各自 schema 与不包含用户文件内容的隐私标记。
- GUI“问题包→回归”必须从 `appiconchanger.issue.v2` 生成脱敏 `case.json`，拒绝包含原始路径或用户文件内容标记不安全的元数据，并在生成后立即通过原生重放校验。
- 自测 JSON 报告，包含通过项、跳过项、失败项、环境信息和可复现命令。
- `backup-info.txt` 必填字段校验：EXE 类 `backup.v2` 必须记录操作 ID、修改前后 SHA256、签名状态与验证结果，同时兼容旧 `backup.v1`；shortcut-only、Squirrel、Chrome / Edge PWA 和通用 EXE / 运行时资产备份都必须记录应用类型、风险、目标、快捷方式、图标文件和资产状态。备份列表、预览清理和实际清理必须复用同一套摘要读取逻辑；`runtime` 筛选必须识别 `runtime-assets-info.txt` 与 `Runtime asset sync: enabled`。shortcut-only 回滚必须拒绝非 `Backup type: shortcut-only` 或夹带 `.exe` 文件的目录；PWA 回滚必须拒绝非 `Backup type: pwa`、app-id / Web Applications 目录 / 源图标不匹配或夹带 `.exe` 文件的目录；Squirrel 回滚必须拒绝非 `Backup type: squirrel`、真实 `app-*` EXE 不匹配、夹带 `Update.exe` 或根图标目标不是 `.ico` 的目录。
- 备份列表必须显示时间、备份类型、应用类型、风险等级、目标 EXE、快捷方式、运行时资产和路径；切换类型筛选后自动刷新。
- 可选安装器自测：静默安装、临时桌面 / 开始菜单快捷方式图标检查、安装目录自检、静默卸载。
- 最近备份回滚。
- 指定备份回滚。
- 小黑课堂路径存在时，验证预检查能识别 `EXAM.ICO`。
- 冻结分享包未被重打。

自动验收会在临时目录里复制 `notepad.exe` 做测试，结束后清理临时目录。它会在 `%LOCALAPPDATA%\AppIconChanger\Icons` 生成测试 ICO，这是正常数据缓存。

## 一键完整验收

先用 `Build-Release-Native.cmd` 生成新的版本化候选包。解压 EXE 包后，在候选目录运行：

```cmd
AppIconChanger-SelfTest.exe -MergeFieldEvidence "C:\field-reports" -OutputFieldEvidence ".\field-evidence.json"
AppIconChanger-SelfTest.exe -ValidateFieldEvidence ".\field-evidence.json"
AppIconChanger-SelfTest.exe -InstallerPath ".\AppIconChangerSetup.exe" -SourcePackage ".\AppIconChanger-Source.zip" -ReleaseManifest ".\AppIconChanger-Release.json" -RegressionCases ".\RegressionCases" -FieldEvidencePath ".\field-evidence.json" -RequireFieldEvidence -ReportPath ".\release-readiness.json"
```

也可以在安装版 GUI 使用 `附加证据`、`合并证据` 与 `校验证据` 完成现场证据整理和前两步发布检查；GUI 只负责选择 JSON、矩阵项、证据文件 / HTTPS 链接和文件夹，实际附加、合并与校验仍由原生 `NativeFieldEvidenceService` 执行。证据未补齐时应显示警告和缺口，不应作为程序崩溃或命令失败处理。

通过标准：

- 新 EXE 包、安装器包和源码包构建成功，文件名带版本号与时间戳，不覆盖冻结包。
- 三个 ZIP 通过 `AppIconChanger.BuildTools.exe verify-release`；生成后的 release manifest 必须再通过 `AppIconChanger.BuildTools.exe verify-manifest`，校验清单契约、三个 ZIP 的字节数和 SHA256，且不得把缺少现场证据的候选包误标为可发布。生产包内 `.ps1`、`.pdb`、`.dll`、`bin`、`obj` 数量均为 `0`。
- EXE 包和源码包必须包含 `Resources/Fonts/MaoKenTangYuan.ttf` 与 `Resources/Fonts/OFL-MaoKenTangYuan.txt`，保证内置软萌字体和授权说明不会漏包。
- 使用 `-SourcePackage <AppIconChanger-Source-*.zip>` 验证源码包可在临时目录独立重建原生 EXE 包，并确认源码包包含 `RegressionCases` 下的脱敏 `case.json` 基线且能被当前原生重放器通过；该验证直接调用 MSBuild，不通过 PowerShell 或 cmd。使用 `-ReleaseManifest <AppIconChanger-Release-*.json>` 验证发布清单契约、三个 ZIP 的字节数和 SHA256。
- 运行时源码扫描没有 PowerShell 后台调用，也没有直接或通过变量别名启动 `cmd.exe`、`powershell.exe` 或 `pwsh.exe` 的 shell host 写法；应用识别和诊断只能识别受保护宿主名称，不能把它们当执行器启动。release manifest 的 `RuntimeBoundary.ForbiddenBackendHosts` 必须同步列出这些禁止后台宿主，`AllowedProductionChildProcessPurposes` 和 `AllowedProductionChildProcessLedger` 只能描述原生 UAC、自身图标 Updater/worker、原生卸载清理、Explorer 定位输出和图标缓存刷新这类非后台用途。任何新增 `Process.Start` / `ProcessStartInfo` 生产源码都必须进入账本，否则发布构建失败。
- `AppIconChanger.exe -SelfTest` 通过原生 GUI 与 DPI 布局检查。
- `AppIconChanger-SelfTest.exe` 的 Core、GUI、外部回归和隔离安装 / 自检 / 卸载全部通过。
- 自检记录包含并通过 `Production package boundary / 生产包边界`，证明 EXE 包和安装目录没有脚本后台、调试文件或半成品构建目录。
- 自检记录包含并通过 `PowerShell-free native launch / 无 PowerShell 环境启动`，并在该测试中监控 PowerShell 与 cmd 宿主后代进程。
- 安装器生命周期自检必须通过隔离参数调用 GUI 使用的同一安装桥接（`/testuiinstallbridge`），防止安装按钮与核心 `Install` 参数签名失配；随后读取已安装版 `AppIconChanger-SelfTest.exe` 生成的 JSON，并确认其中 `RuntimeBackend=native-csharp`、`CoreRuntime=NativeCore`、`PowerShellBackendAllowed=false`，`PowerShell-free native launch / 无 PowerShell 环境启动` 记录为 `passed`，且 `PowerShellChildProcessGuardPassed=true`、`ShellHostChildProcessGuardPassed=true`。
- 覆盖安装必须删除旧 `AppIconChanger.install-manifest.txt` 中已不属于新包的程序文件，同时保留未列入 manifest 的 `AppIconChanger_Backups` 等用户备份目录；隔离安装器自测必须同时验证这两个边界。
- 安装器生命周期自检必须把安装器源文件设为只读，验证首次安装不会把只读属性传播到 `Uninstall-AppIconChanger.exe`；再把旧卸载器和一个载荷文件设为只读后执行覆盖升级，确认安装器自动规范化属性。自检还必须在文件切换中途注入失败，逐项核对旧文件 SHA256、原属性、安装清单全部恢复，且不残留 `.appiconchanger-stage-*` 或 `.appiconchanger-backup-*` 临时目录。
- 报告中 `RuntimeBackend=native-csharp`、`CoreRuntime=NativeCore`、`PowerShellBackendAllowed=false`、`PowerShellRequired=false`、`PowerShellChildProcessGuardPassed=true`、`ShellHostChildProcessGuardPassed=true`、`InstallerValidated=true`、`SourcePackageValidated=true`、`ReleaseManifestValidated=true`、`RegressionCasesValidated=true`。
- 外部现场报告覆盖 Windows 10/11、六类真实应用、100/125/150/200 DPI、普通/管理员权限和 SmartScreen/UAC 安全提示矩阵后，`FieldEvidenceReady=true`。
- 只有 `MissingEvidence` 为空且 `ReleaseReady=true`、`ReadyToPublish=true` 时才能批准公开发布。
- 没有现场证据时，自测可以通过，但必须明确输出 `ReadyToPublish=false` 和完整的 `FieldEvidenceMissingDetails` 缺口矩阵，不得覆盖或发布旧冻结包。

`Test-AppIconChangerDocs.ps1`、`Test-AppIconChangerGoalCoverage.ps1` 和旧验收脚本只属于源码仓库开发审计，不进入生产 ZIP，也不是安装版后台。

## 稳定内测记录

当前内测包固定为：

```text
%USERPROFILE%\Desktop\AppIconChanger-Exe-20260611-145018.zip
```

内测期间不覆盖该 zip，不替换旧冻结包。每轮测试后运行：

```cmd
Export-InnerTestReport.cmd
```

通过标准：

- 报告中 `AppIconChanger.exe -SelfTest` 退出码为 `0`。
- 报告中 `AppIconChanger-SelfTest.exe` 退出码为 `0`，除非明确选择跳过。
- 包内 `.ps1` 数量为 `0`。
- 手动测试表记录 SmartScreen、UAC、真实应用、回滚和诊断导出结果。
- `New-AppIconChangerFieldTestReport.cmd` 生成跨设备 / 真实应用 / DPI 现场测试矩阵，并回填 3 台设备、6 类真实应用和 4 档 DPI 证据。
- 多台设备各自产生报告时，用 `AppIconChanger-SelfTest.exe -MergeFieldEvidence <文件夹> -OutputFieldEvidence <json>` 合并，再运行 `AppIconChanger-SelfTest.exe -ValidateFieldEvidence <json>`；证据只记录路径指纹、状态和检测摘要，不复制用户图片内容。导出的 Markdown 必须说明强证据格式，并对每个 observed 项提示是否仍需补 `*-sha256=<64 hex>` 或 `http/https` 引用。发布校验必须同时检查矩阵完整性和证据质量：每个 observed OS / 应用类别 / DPI / 权限模式 / 安全提示项都要有 `*-sha256=` 或 `http/https` 证据引用，报告必须包含 64 位 EXE SHA256，且不能包含完整 `C:\...` 路径；`synthetic`、`placeholder`、`待填写`、`已截图` 等占位证据必须被拒绝。
- `AppIconChanger-SelfTest.exe -AttachFieldEvidence <json> -EvidenceSection <os|privilege|app|dpi|security> -EvidenceId <id> -EvidenceArtifact <file-or-url>` 必须能把截图、诊断、自检 JSON 或问题包转换成隐私安全的 SHA256 引用并写回报告；写回后不得出现完整本地路径，Markdown 也要同步刷新。
- GUI `附加证据`、`合并证据` 和 `校验证据` 与上述命令等价，供普通内测用户不用命令行完成现场证据门禁检查。
- 至少 3 个环境完成记录后，再决定是否重新打包或做安装包。

## 受保护包验收

源码稳定后，如需生成“隐藏源码”的分享包，运行：

```cmd
Build-ProtectedPackage.cmd
```

通过标准：

- 在源码目录 `Builds` 下生成新的 `AppIconChanger-Protected-时间戳` 文件夹和同名 zip。
- 受保护包里的核心 `.ps1` 不再直接暴露明文源码。
- 在受保护包目录运行 `AppIconChanger-SelfTest.cmd` 仍然通过。
- 原冻结包 `%USERPROFILE%\Desktop\AppIconChanger.zip` 的大小和时间戳不变。

边界说明：受保护包使用本地运行时解密，能防普通查看和误改，不能承诺抵抗专业逆向。

## 原生 EXE 包验收

如需生成 EXE 形态测试包，运行：

```cmd
Build-Native.cmd Builds\AppIconChanger-Native
```

通过标准：

- 输出目录只包含 `AppIconChanger.exe`、`AppIconChanger-SelfTest.exe`、`AppIconChanger-Updater.exe`、文档和 `Resources`。
- 包目录不包含 `.ps1`、`.pdb`、`.dll`、`bin` 或 `obj`。
- 三个 EXE 都嵌入 `Resources\ProductIcon.ico`。
- EXE 包和安装目录包含 `Resources\ProductIcon.ico`，GUI self-test 必须确认 `Window.Icon` 已设置。
- `AppIconChanger.exe -SelfTest` 必须通过原生 GUI 布局和字体清晰度检查，覆盖 100%、125%、150%、200% 模拟缩放下的关键控件尺寸和横向溢出；小字号控件不得使用糖圆体或 Light 字重，主界面文字不低于 8.75pt，提示文字对比度必须达到内部清晰度阈值。
- `AppIconChanger.exe -SelfTest` 必须同时确认实际进程为 `PerMonitorV2`；EXE 包和安装目录必须包含主程序、SelfTest、Updater 对应的三个 `.exe.config`。
- 安装器保持单 EXE，并通过内嵌 manifest 让安装、完成、错误和卸载确认界面使用 PerMonitorV2；隔离安装测试必须执行安装器 DPI 布局审计并确认三个配置文件进入安装清单。
- 诊断文本必须记录 DPI awareness、窗口/系统 DPI、缩放百分比、显示器名称和 DPI 配置来源。
- 打开 GUI 后，主窗口进程应属于 `AppIconChanger.exe`，任务栏应读取产品图标资源；修改、回滚、诊断、UAC 和自身图标更新均不得启动 PowerShell。
- `AppIconChanger-SelfTest.exe` 全部通过。
- `AppIconChanger.exe -SelfTest` 返回成功。
- 原生 Core fixture 能处理中文路径、日文路径、空格路径、Squirrel、PWA、Flutter、系统启动器、图片签名和较长路径临时样例；`AppIconChanger-SelfTest.exe -RegressionCases <file-or-directory>` 能批量重放脱敏 `case.json` 并拒绝被篡改的策略或建议。
- 问题包导出、结构化失败分类、脱敏回归用例转换和备份清理都由原生 Core 自检覆盖。
- `AppIconChanger-Updater.exe` 存在，并且安装版 GUI 有 `更换本工具图标` 按钮。
- `AppIconChanger-SelfTest.exe -ReportPath <json>` 会生成机器可读验收报告，包含环境、逐项记录、统计和 `ReproCommand`。
- 原冻结包 `%USERPROFILE%\Desktop\AppIconChanger.zip` 的大小和时间戳不变。

边界说明：当前生产 EXE 为原生 C# GUI 与 Core，不携带、不释放也不启动 PowerShell 后台。旧脚本只用于源码目录中的开发期回归，不进入安装包。

## 实验安装包验收

自动化隔离验收使用 `/testisolated`，并同时传入显式 `/dir=`、`/desktopdir=`、`/startmenudir=`。该模式不会写入或删除当前用户卸载注册表项，生成的卸载快捷方式也会保留同一组隔离参数，避免测试覆盖现有安装记录。

如需生成安装器，运行：

```cmd
Build-InstallerPackage.cmd
```

通过标准：

- 在源码目录 `Builds` 下生成新的 `AppIconChanger-Installer-时间戳` 文件夹和同名 zip。
- `AppIconChangerSetup.exe` 和安装后的 `Uninstall-AppIconChanger.exe` 都嵌入产品图标。
- `AppIconChangerSetup.exe /quiet /dir="<临时目录>"` 能静默安装。
- 安装器支持测试用快捷方式目录：`/desktopdir=<临时桌面目录>` 和 `/startmenudir=<临时开始菜单目录>`。
- `AppIconChanger-SelfTest.exe -InstallerPath <AppIconChangerSetup.exe>` 必须完成静默隔离安装、快捷方式目标和 `IconLocation` 检查、安装目录原生自检、静默卸载。
- 安装目录包含 `AppIconChanger.exe`、`AppIconChanger-SelfTest.exe`、`AppIconChanger-Updater.exe` 和 `Uninstall-AppIconChanger.exe`，不包含 `.ps1`。
- 安装后 `AppIconChanger-SelfTest.exe` 通过。
- 普通安装模式必须创建当前用户卸载项：`HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\AppIconChanger`。
- `/testisolated` 模式必须证明该卸载项在安装前后完全不变。
- `Uninstall-AppIconChanger.exe /uninstall /quiet` 能静默卸载普通安装；隔离验收使用相同的 `/testisolated` 和显式目录参数卸载。
- 卸载后的安装目录删除由原生临时 cleanup worker 完成，不调用 `cmd.exe` 做延迟删除。

## 本工具自身图标

- 在安装版 GUI 中选择图片，点击 `更换本工具图标`。
- 主程序关闭后由 `AppIconChanger-Updater.exe` 替换安装目录中的主程序、自检、诊断、命令行入口、Updater 和卸载器图标资源。
- 更新后桌面快捷方式、开始菜单快捷方式和卸载快捷方式的 `IconLocation` 都指向对应 EXE 的 `,0`。
- 安装目录出现 `AppIconChanger_SelfIconBackups\yyyyMMdd-HHmmss` 备份。
- 更新完成后 AppIconChanger 会重新打开；如果桌面仍显示旧图标，刷新桌面或重启资源管理器。
- 桌面快捷方式、开始菜单快捷方式和卸载项指向带产品图标的 EXE。
- 原 EXE 内测包和旧冻结包大小、时间戳不变。
- 自身图标更新后的临时 worker 清理由 `AppIconChanger-Updater.exe -CleanupTempFolder` 完成，不调用 `cmd.exe`。

边界说明：这是当前用户级实验安装器，不做代码签名、不做自动更新、不申请管理员权限。

## 手动验收

这些场景不能完全自动化，需要人工确认：

- 公共桌面 `.lnk` 触发一次 UAC；用户取消 UAC 后不继续修改。
- 小黑课堂这类应用启动后会把 `.lnk` 写回 `IconLocation = ,0`；增强模式必须同时使用 EXE 图标资源和刷新缓存。
- 运行时图标资产场景：预检查应显示 `EXAM.ICO` 或 Flutter `icon*`，应用后重启目标软件查看任务栏 / 窗口图标。
- Squirrel / Discord 场景：预检查应识别 `Update.exe --processStart`，真实 EXE 应进入 `app-*` 版本目录，并显示根目录或运行时 `app.ico`；应用时应同步真实 EXE 和根目录 `app.ico`，回滚能恢复两者和快捷方式 IconLocation。
- Chrome / Edge PWA 场景：预检查应识别 PWA 图标源目录，应用时同步源 `.ico`、`.ico.md5`、桌面快捷方式和内部快捷方式，回滚能恢复源 `.ico` 和 `.ico.md5`。
- 实验覆盖场景：浅/中/深三档只在明确勾选后生效；浅层不应扫到普通业务图片。
- MSIX / UWP 场景：只在测试机上勾选极高风险实验项，预检查应显示包名、安装目录、Manifest 和视觉资产；失败时以诊断解释为通过标准，不要求强行修改。
- 如果任务栏仍旧显示旧图标，确认是否为 Windows 固定项缓存；取消固定后重新固定，或注销再登录。

现场测试记录入口是原生 GUI 的 `现场验收` 按钮。报告使用匿名设备 ID 形成稳定文件名；同一设备每次选择真实目标后再次导出，会在同一份 `appiconchanger.field-evidence.v1` JSON 与 Markdown 中累计已观察的应用类别和 DPI。

报告必须包含匿名设备 ID、Windows 版本、EXE SHA256、`powerShellRequired=false`、六类应用矩阵、四档 DPI 矩阵、完成度统计和 `completion.missingEvidence` 机器可读缺口 ID，并且不能包含完整目标路径。当前系统 DPI 应自动写入已观察记录；原生 self-test 必须验证 schema、矩阵数量、跨次累计、Markdown 输出、`Missing Evidence IDs` 缺口清单、证据质量门禁和路径隐私边界。

发布前人工收集至少六类真实应用报告：普通软件、Flutter、Electron/Squirrel、Chrome/Edge PWA、WSL/system launcher、Program Files 软件。每个已观察项目应附 self-test JSON、截图、诊断或问题包的 SHA256 摘要或可访问证据链接；DPI 100/125/150/200%、普通/管理员权限、SmartScreen/Defender 提示和 UAC 取消行为也需要真实证据。证据未补齐时只能视为代码自检通过，不能标记发布完成。

## 通过标准

- `AppIconChanger-SelfTest.cmd` 全部 `[PASS]`，没有 `[ERROR]`。
- 手动 UAC 取消行为不产生半成品修改。
- 小黑课堂预检查能显示 `C:\allapp\xiaoheiclass\EXAM.ICO`。
- 回滚后 EXE、`.lnk` 记录、运行时 `.ico` 都恢复。
- `%USERPROFILE%\Desktop\AppIconChanger.zip` 仍保持冻结状态，除非明确决定重新打包。

## 当前边界

- UWP / MSIX / Microsoft Store 应用只作为极高风险实验项尝试视觉资产，不列入稳定能力承诺。
- 不绕过签名或系统保护。
- 不批量替换普通业务图片、logo 或内容素材。
- 对不能稳定替换的应用，优先导出诊断并解释原因，不承诺强行突破。

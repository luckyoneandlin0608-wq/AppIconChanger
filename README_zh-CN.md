# AppIconChanger 使用说明

> 原生化状态：安装版主 GUI、Core、自检、诊断、回滚、更新器、构建和安装器均为原生 C# / MSBuild 链路。普通 `.lnk`、Chrome/Edge PWA、标准 EXE 图标资源、Flutter/同目录/白名单运行时资产、问题包和备份维护都不依赖 PowerShell。MSIX/UWP 仅保留诊断，不执行高风险兼容修改。详细边界见 `NATIVE_CORE_MIGRATION_zh-CN.md`。
>
> 默认 EXE/安装包只包含原生 GUI、原生自检和原生更新器，不携带 PowerShell 后台载荷。旧开发者 CLI 仅在构建时显式使用 `-IncludeLegacyTools` 后生成。

Store / UWP / MSIX 快捷方式如果通过 `explorer.exe shell:AppsFolder\...` 启动，会被单独识别为 `msix-uwp`。这类目标默认只诊断并显示风险，禁用快捷方式、EXE、运行时资产和视觉资产写入；工具不会接管 `WindowsApps` 权限，也不会把 `explorer.exe` 当成目标应用去修改。

这个工具用于更换 Windows 应用图标。默认只修改快捷方式 `.lnk`，不改软件本体；勾选增强项后，才会尝试修改 EXE 图标资源或运行时图标资产。

当前 GitHub 二进制包未签名，SmartScreen 可能显示“未知发布者”。SmartScreen 信誉提示与 Microsoft Defender 的恶意软件或潜在有害应用检测不是一回事；如果 Defender 报出检测，请不要关闭保护或添加排除项。应保留检测名称、文件 SHA256 和对应源码提交，并通过安全报告渠道提交调查或向 Microsoft 申报疑似误报。

当前版本：`0.3.2-beta-localization-v1`

### Microsoft Store 版

Store/MSIX 是与 GitHub 桌面完整版并行的安全发行线，不覆盖旧包。Store 版仅修改用户目录中的 `.lnk` 快捷方式，以及 Chrome/Edge PWA 的专用图标源、MD5 和快捷方式；EXE、Flutter/Electron 等运行时资产、深度资源扫描、受保护目录、UAC、自身图标和其他 MSIX/UWP 写入全部禁用。EXE 仍可识别和诊断，但不能应用或回滚程序本体。构建和 Partner Center 门禁见 `STORE_SUBMISSION_zh-CN.md`。

### 界面语言

- 安装器启动后先选择“简体中文”或“English”，安装界面、主程序、Updater 与错误弹窗随后只显示所选语言；语言选择器本身保留双语，避免首次启动时无法辨认。
- 语言设置保存在 `%LOCALAPPDATA%\AppIconChanger\settings.json`，不写入 Windows 字体或系统语言设置。覆盖升级会沿用原选择；在安装器中重新选择或点击主界面右上角语言按钮可以切换，主程序会重启以完整刷新布局。
- 自动化或排障可使用 `--language=zh-CN` 或 `--language=en-US` 临时指定语言。诊断信息会记录当前语言、来源和设置文件路径，但不会复制设置文件内容。
- 日志、预检查和技术报告保留稳定的机制 ID、路径与 SHA256；可见标题、说明和操作结果按当前语言显示，不再并排显示中英文。

## 推荐用法

1. 双击安装版或解压版的 `AppIconChanger.exe`。
2. 拖入或浏览选择桌面快捷方式 `.lnk`，也可以选择程序 `EXE`。
3. 拖入或浏览选择图片 / `.ico`。
4. 先点击 `预检查` 看将修改什么、是否需要管理员权限、有没有明显风险。
5. 按需要勾选增强项，然后点击 `应用所选方案`。

默认推荐配置是：

- 基础 `.lnk` 换图标。
- 快捷方式元数据通过 Windows Unicode Shell Link API 读写，支持包含中文、日文和空格的路径。
- 刷新 Windows 图标缓存。

增强项按需勾选：

- `同步 EXE 图标资源（任务栏 / Alt+Tab）`
- `同步运行时图标资产（托盘 / 小任务框）`
- `刷新 Windows 图标缓存`，增强模式会自动启用并锁定

拖拽识别只作用于对应输入框，不是整个窗口：应用入口拖到第一行，图片拖到第二行，备份拖到回滚输入框。

### 已管理应用与更新后重应用

每次图标方案成功完成后，原生 Core 会在 `%LOCALAPPDATA%\AppIconChanger\ManagedApps` 建立一份管理档案，并把所选图片复制为该档案的私有图标源。档案记录应用类型、真实 EXE 基线、快捷方式 `IconLocation`、运行时图标资产摘要、原方案选项和最近备份；删除原始图片不会让重应用失去图标源。

主程序启动时只执行一次轻量扫描，也可以通过 `已管理应用` 手动扫描。检测到 Squirrel `app-*` 切换、EXE 更新、快捷方式图标复位或运行时资产被覆盖时，界面只提示状态，不会静默修改文件。用户选择 `重应用选中` 后，工具会再次确认风险、按需申请一次 UAC、创建新备份，再复用现有原生快捷方式、EXE、PWA 和运行时资产事务完成重应用。

`停止管理` 只删除选中档案和它的私有图标源副本，不删除 `%LOCALAPPDATA%\AppIconChanger\Icons`、历史备份或目标应用文件。MSIX/UWP、受保护系统 EXE 和无法安全识别的目标仍然只诊断，不进入自动重应用范围。本版本没有常驻服务、计划任务或后台 watcher。

## 稳定验收

源码进入重新打包或安装包前，先生成原生包并运行：

```cmd
Build-Native.cmd
..\AppIconChanger-native-build\AppIconChanger-SelfTest.exe -ReportPath "%TEMP%\AppIconChanger-Native-SelfTest.json"
```

源码目录里的 `AppIconChanger-SelfTest.cmd` 是开发便捷入口：它会先确保原生包已构建，再启动 `AppIconChanger-SelfTest.exe`。生产 EXE 包和安装目录不包含这个 `.cmd`，也不会把它当后台运行器。
`Invoke-AppIconChangerAcceptance.cmd`、`Build-ExePackage.cmd` 和 `Build-ProtectedPackage.cmd` 只保留给源码开发、旧包对照和迁移期验收；稳定内测路径使用 `Build-Release-Native.cmd`。非 Store 的受信任发布可使用 GitHub OIDC + Microsoft Artifact Signing，见 `ARTIFACT_SIGNING_zh-CN.md`；已有 OV/EV 证书库或硬件令牌时，也可继续使用 `Build-Release-Signed.cmd`，见 `SIGNING_zh-CN.md`。
Artifact Signing 候选会先用 `Test-AppIconChangerSignatures.ps1` 验证三个程序 EXE，再从已签名载荷生成安装器、签名安装器，并要求四个 EXE 的发布者证书一致；工作流不会自动覆盖旧包或创建 GitHub Release。

源码维护还保留一组文档一致性和现场证据入口索引，方便旧验收脚本检查但不进入生产运行链路：`New-AppIconChangerFieldTestReport.cmd`、`Test-AppIconChangerFieldEvidence.cmd`、`Test-AppIconChangerFieldEvidence`、`Merge-AppIconChangerFieldReports.cmd`、`Test-AppIconChangerReleaseReadiness.cmd`。旧脚本报告中的 `Evidence`、`http/https`、`发布就绪 JSON`、`EXE 包入口生成现场测试报告模板`、`RunOptions`、`ReproCommands` 字段仍作为迁移期对照；原生问题包字段包括 `IssueSummaryUsed`、`IssueSummarySchema`、`PrimaryFinding`、`PrimaryFindingId`。

迁移期 CLI 名称也保留在文档一致性索引里：`AppIconChanger-IssuePackage.exe`、`Resolve-AppIconChangerFailure.exe`、`New-AppIconChangerRegressionCase.exe`、`Test-AppIconChangerRegressionCases.exe`、`New-AppIconChangerFieldTestReport.exe`、`Test-AppIconChangerFieldEvidence.exe`、`Merge-AppIconChangerFieldReports.exe`、`Test-AppIconChangerReleaseReadiness.exe`、`Test-AppIconChangerGoalCoverage.exe`。当前稳定方向是把这些能力收敛进原生 `AppIconChanger.exe`、`AppIconChanger-SelfTest.exe` 和 `AppIconChanger-Updater.exe`。

这会自动测试基础换图标、直接 EXE 识别、WSL / system launcher 安全禁用、Flutter / Squirrel / Chrome PWA / Edge PWA 样例识别、Squirrel 真实 app-* EXE / 根目录 `app.ico` 同步和回滚、Chrome / Edge PWA 图标源 / `.md5` / 内部快捷方式同步和回滚、伪装 ICO 和损坏 PNG 处理、中文 / 日文 / 空格 / 较长路径、EXE 资源修改、运行时资产、诊断与问题包、回归用例、累计现场验收、备份清理和 GUI 布局，并生成 JSON 验收报告。
当前 self-test 也会导出问题包，并从问题包生成一个脱敏回归用例，确认失败分类可以进入后续回归测试。

self-test JSON 报告包含 `ReportSchemaVersion`、`RuntimeBackend=native-csharp`、`CoreRuntime=NativeCore`、`PowerShellBackendAllowed=false`、`Environment`、`ReproCommand`、`Counts` 和 `Records`。复现命令直接指向 `AppIconChanger-SelfTest.exe`，报告明确记录 `PowerShellRequired=false`，并在顶层写入 `PowerShellChildProcessGuardPassed=true/false` 与 `ShellHostChildProcessGuardPassed=true/false`。

自检还包含 `Production package boundary / 生产包边界`：当前运行目录必须包含三个原生入口和产品资源，不得混入 `.ps1`、`.cmd`、`.bat`、`.vbs`、`.pdb`、`.dll`、`bin` 或 `obj`。这条检查用于防止解压版或安装版退回到脚本后台、调试输出或半成品构建目录。

原生自检还会用一个临时“无 PowerShell 环境”再次启动 `AppIconChanger.exe -SelfTest`：子进程只保留最小 Windows PATH，并清空 `PSModulePath`。自检同时监控这次启动的子进程树；如果出现 `cmd.exe`、`powershell.exe`、`pwsh.exe` 或 `powershell_ise.exe` 后代进程，会直接失败，并把 `ShellHostChildProcessGuardPassed` 写为 `false`。这不是卸载 PowerShell，而是验证正式 GUI/Core 不依赖 PowerShell 或 cmd 作为后台。

发布验收还会输出 `InstallerValidated`、`SourcePackageValidated`、`ReleaseManifestValidated`、`RegressionCasesValidated`、`AuthenticodeValidated`、`AuthenticodeStatus`、`FieldEvidenceReady`、`ReleaseReady`、`ReadyToPublish`、`MissingEvidence`、`FieldEvidenceMissingDetails` 和 `NextActions`。`FieldEvidenceMissingDetails` 会按 `os`、`app`、`dpi`、`privilege`、`security` 列出仍缺的现场证据 ID；即使还没有提供现场报告，也会给出完整待补矩阵。本机自测全部通过只代表当前机器测试通过；缺少安装器生命周期、源码包独立重建、发布清单契约、持久化回归用例、有效且同证书的 Authenticode 签名或真实设备现场证据时，`ReadyToPublish` 必须保持 `false`。

完整的原生发布门禁示例：

```bat
AppIconChanger-SelfTest.exe -InstallerPath ".\AppIconChangerSetup.exe" -SourcePackage ".\AppIconChanger-Source.zip" -ReleaseManifest ".\AppIconChanger-Release.json" -RegressionCases ".\RegressionCases" -FieldEvidencePath ".\field-evidence.json" -RequireFieldEvidence -ReportPath ".\release-readiness.json"
```

多台机器生成的现场报告用同一个原生自检程序合并和校验，不需要旧脚本：

```bat
AppIconChanger-SelfTest.exe -MergeFieldEvidence "C:\field-reports" -OutputFieldEvidence ".\field-evidence-merged.json"
AppIconChanger-SelfTest.exe -ValidateFieldEvidence ".\field-evidence-merged.json"
```

安装版 GUI 也提供同等入口：点击 `合并证据` 选择多台设备报告所在文件夹，再点击 `校验证据` 检查是否已覆盖 Windows 10/11、六类真实应用、100/125/150/200 DPI、普通/管理员权限，以及 SmartScreen/Defender 和 UAC 取消这两类安全提示场景。校验未通过会显示缺口，但不会当成程序错误。

合并后的报告必须同时覆盖 Windows 10、Windows 11、六类真实应用、100/125/150/200 DPI、普通/管理员权限和安全提示矩阵，才会把 `releaseReady` 置为 `true`。发布校验还会做证据质量检查：每个 observed 项必须带 `*-sha256=` 证据摘要或 `http/https` 证据引用，报告必须包含当前 EXE 的 64 位 SHA256，且不得出现完整 `C:\...` 裸路径。`synthetic`、`placeholder`、`待填写`、`已截图` 这类占位或叙述性文字不能通过发布门禁。

指定报告位置：

```cmd
AppIconChanger-SelfTest.exe -ReportPath "%TEMP%\AppIconChanger-SelfTest.json"
```

如需连安装器一起验收：

```cmd
AppIconChanger-SelfTest.exe -InstallerPath ".\AppIconChangerSetup.exe" -ReportPath "%TEMP%\AppIconChanger-Installer-SelfTest.json"
```

安装器验收会运行已安装目录中的 `AppIconChanger-SelfTest.exe`，并读取其 JSON 报告，确认安装后的程序报告 `RuntimeBackend=native-csharp`、`CoreRuntime=NativeCore`、`PowerShellBackendAllowed=false`，同时通过 `PowerShell-free native launch / 无 PowerShell 环境启动`，且 `PowerShellChildProcessGuardPassed=true`、`ShellHostChildProcessGuardPassed=true`。这能防止“免安装包自测正常，但安装版缺少无后台宿主验证”的回归。
安装后的自检也必须通过 `Production package boundary / 生产包边界`，确认安装目录没有脚本后台、调试文件或 `bin/obj` 构建目录。

完整发布候选可以运行：

```cmd
Build-Release-Native.cmd ".\Builds\Release-Candidate" 0.3.2-beta-localization-v1
```

它会通过 C# / MSBuild 一次生成版本化 EXE 包、安装器包、原生源码包和 SHA256 清单。release manifest 会写入 `RuntimeBackend=native-csharp`、`CoreRuntime=NativeCore`、`PowerShellBackendAllowed=false`、`PowerShellRequired=false`、`NativeRuntimeBoundaryVerified=true`、`ReleaseZipBoundaryVerified=true`、`ProductionPackageBoundaryVerified=true`、`ReadyToPublish=false` 和 `MissingEvidence`。清单还会写入机器可读的 `RuntimeBoundary`：生产包不得包含脚本入口，不允许 shell host 后台子进程，并列出禁止作为后台执行器的 `cmd.exe`、`powershell.exe`、`pwsh.exe` 和 `powershell_ise.exe`；允许的子进程用途必须出现在 `AllowedProductionChildProcessLedger`，目前仅限原生 UAC 自启动、自身图标 Updater/worker、原生卸载清理、Explorer 定位输出文件和 `ie4uinit` 图标缓存刷新。清单中的 `FieldEvidenceRequirements` 会列出 Windows 10/11、六类真实应用、100/125/150/200 DPI、普通/管理员权限、SmartScreen/Defender 和 UAC 取消等发布前必须补齐的现场证据矩阵，并要求每项证据使用 SHA256 或 https 强引用。构建会在生成清单前验证三个 ZIP 的内容边界，并在生成后立刻运行 `verify-manifest`，反向校验清单契约、三个 ZIP 的字节数和 SHA256；如果清单字段缺失、过期或把候选包误标为可发布，构建会失败。EXE 包和源码包必须同时包含 `Resources/Fonts/MaoKenTangYuan.ttf` 与 `Resources/Fonts/OFL-MaoKenTangYuan.txt`，避免 UI 字体或授权文件漏包；源码包还必须包含 `RegressionCases` 下的脱敏 `case.json` 回归基线。验证器会自动扫描 `NativeGui`、`NativeCore`、`NativeUpdater`、`NativeInstaller` 下的全部 C# 运行时源码，不依赖人工维护的不完整文件清单；发现 PowerShell 后台标记、直接启动 `cmd.exe` / `powershell.exe` / `pwsh.exe`，或先把这些宿主保存到变量再交给 `ProcessStartInfo` / `Process.Start` 的写法时立即终止发布。生产运行源码只要出现 `Process.Start` 或 `ProcessStartInfo`，对应文件还必须进入子进程账本并包含用途标记，防止后续把脚本后台或未审计外部进程重新塞回正式包。生成后仍应运行上面的原生 Core 与安装器 self-test，并合并真实设备现场证据后才能把发布状态改为可发布。

发布清单还包含 `Authenticode` 策略。默认内测构建记录 `AppliedDuringBuild=false` 并列出 `authenticode-signature-not-applied`；只有传统 `Build-Release-Signed.cmd` 或手动 `Artifact-signed release candidate` 工作流在三个原生 EXE 和安装器完成 SHA-256 签名、RFC 3161 时间戳及 `signtool verify /pa /all /v` 验证后，才记录 `AppliedDuringBuild=true`。云签名工作流还要求四个 EXE 的发布者证书 thumbprint 完全一致。

每次顶层 MSBuild 构建都会生成独立 `BuildInstanceId`，并把 C# 项目的中间文件隔离到 `obj\NativeBuild\<配置>\<实例>` 下。这样同时运行普通 EXE 构建和 release 构建时，不会争抢项目本地 `obj\Release`、PDB 或 ResolveAssembly 缓存文件。

原生 GUI、SelfTest 和 Updater 使用随 EXE 分发的 `PerMonitorV2` 配置；请不要单独取走 EXE 而删除同名 `.exe.config`。安装器为了保持单 EXE，使用内嵌 PerMonitorV2 manifest，复制出的卸载器会继承同一 DPI 声明。主窗口、安装器和独立对话框会按当前显示器工作区限制尺寸，并在 100%、125%、150%、200% 缩放下保持可滚动。

清理构建中间文件可运行：

```cmd
Clean-NativeBuild.cmd
```

它只删除源码目录内的 `obj\NativeBuild`、`obj\NativeRelease` 和旧项目本地 `obj` 缓存，不删除 `Builds`、版本化 release ZIP、冻结包或已安装目录。

目标覆盖审计可以单独运行：

```cmd
Test-AppIconChangerGoalCoverage.cmd
```

它会读取 `PROJECT_GOALS_zh-CN.md`，检查 P0-P9 / G-xxx 目标是否有对应的源码、文档、验收或发布门禁证据锚点，并生成 JSON + Markdown。它不会把跨设备、真实应用和 DPI 现场证据伪装成已完成；这些仍会在 `ManualEvidenceRequired` 和发布就绪门禁里保持 `not-ready`。

完整验收清单见：

```text
VALIDATION_zh-CN.md
```

已知限制见：

```text
KNOWN_LIMITATIONS.md
```

## 稳定内测

当前推荐内测包：

```text
%USERPROFILE%\Desktop\AppIconChanger-Exe-20260611-145018.zip
```

内测电脑先运行 `AppIconChanger-SelfTest.exe`。原生自检会生成 JSON 报告，且不需要 PowerShell。然后在 GUI 中依次选择真实应用、执行预检查与实际修改/回滚，最后点击 `现场验收`。

`现场验收` 会在桌面生成同名 JSON 与 Markdown，schema 为 `appiconchanger.field-evidence.v1`。同一设备使用稳定文件名，后续导出会累积已观察的应用类别、权限状态和 DPI 证据，而不是覆盖成空白模板。报告记录匿名设备 ID、Windows 版本、位数、权限、当前 EXE SHA256、目标类型、风险等级、六类应用矩阵、普通/管理员权限矩阵、100/125/150/200% DPI 矩阵，以及 SmartScreen/Defender、UAC 取消安全提示矩阵；默认不记录完整目标路径。JSON 的 `completion.missingEvidence` 会按 `os`、`app`、`dpi`、`privilege`、`security` 输出仍缺的机器可读 ID；Markdown 会生成 `Missing Evidence IDs / 待补证据 ID`，可直接配合 GUI `附加证据` 使用。导出的 Markdown 会在顶部写明强证据格式，并在每个矩阵项旁提示当前自动证据是否还需要补 `*-sha256=<64 hex>` 或 `https://...`。发布校验会拒绝缺少 64 位 SHA256、缺少 observed 项可审计证据、含有完整 Windows 路径或只包含占位文字的现场证据。

六类应用分别是：普通软件、Flutter、Electron/Squirrel、Chrome/Edge PWA、WSL/system launcher、Program Files 软件。每次选择一个真实目标后点击一次 `现场验收`；程序会自动记录当前系统 DPI 和当前权限状态，并保留此前已观察记录。SmartScreen/Defender 是否拦截、用户取消 UAC 后是否停止修改这类行为需要截图、诊断、自检 JSON 或问题包作为强证据，再把对应的 SHA256 摘要或可访问 URL 填回 JSON 的 `evidence` 字段。只有六类真实应用、100/125/150/200% DPI、普通/管理员权限和安全提示矩阵都有可核验证据时，才能人工确认发布；自动自检通过不等于现场验收完成。

不想手改 JSON 时，安装版 GUI 可以点击 `附加证据`，选择现场证据 JSON、矩阵项和截图 / 诊断 / 问题包文件或 HTTPS 链接；也可以用原生自检入口把证据文件自动哈希并写回现场证据。两种方式都只记录文件名和 SHA256 或 HTTPS 引用，不写入完整本地路径：

```bat
AppIconChanger-SelfTest.exe -AttachFieldEvidence ".\field-evidence.json" -EvidenceSection app -EvidenceId browser-pwa -EvidenceArtifact ".\screenshots\pwa-taskbar.png"
AppIconChanger-SelfTest.exe -AttachFieldEvidence ".\field-evidence.json" -EvidenceSection dpi -EvidenceId 150 -EvidenceArtifact ".\screenshots\dpi-150.png"
AppIconChanger-SelfTest.exe -AttachFieldEvidence ".\field-evidence.json" -EvidenceSection os -EvidenceId windows-11 -EvidenceArtifact ".\selftest-win11.json"
AppIconChanger-SelfTest.exe -AttachFieldEvidence ".\field-evidence.json" -EvidenceSection privilege -EvidenceId administrator -EvidenceArtifact ".\selftest-admin.json"
AppIconChanger-SelfTest.exe -AttachFieldEvidence ".\field-evidence.json" -EvidenceSection security -EvidenceId smartscreen-defender -EvidenceArtifact ".\screenshots\smartscreen.png"
AppIconChanger-SelfTest.exe -AttachFieldEvidence ".\field-evidence.json" -EvidenceSection security -EvidenceId uac-cancel -EvidenceArtifact ".\diagnostics\uac-cancel.txt"
```

`-EvidenceSection` 可用 `os`、`app`、`dpi`、`privilege`、`security`。`-EvidenceId` 对应 `windows-10` / `windows-11`、六类应用 ID、`100` / `125` / `150` / `200`、`standard-user` / `administrator`，或 `smartscreen-defender` / `uac-cancel`。GUI `附加证据` 使用同一组 ID。附加后会同步刷新 Markdown，仍可继续使用 `合并证据` 和 `校验证据`。

收集多台设备报告后，可以直接在 GUI 点击 `附加证据`、`合并证据` 和 `校验证据` 完成发布门禁前的现场证据整理与检查；这些入口同样调用原生 C# Core，不启动 PowerShell。

旧 `New-AppIconChangerFieldTestReport.ps1`、合并和发布门禁脚本只保留在开发源码历史基线中，不进入原生 EXE/安装包，也不是用户运行依赖。

## 生成受保护分享包

源码目录保持明文，方便后续维护和排错。需要分享给别人时，再运行：

```cmd
Build-ProtectedPackage.cmd
```

这会在源码目录的 `Builds` 文件夹里生成一个新的时间戳目录和 zip，例如：

```text
Builds\AppIconChanger-Protected-20260611-153000
Builds\AppIconChanger-Protected-20260611-153000.zip
```

受保护包里的核心 `.ps1` 会变成运行壳，源码内容以压缩后的 AES 加密载荷保存，普通打开文件时不会直接看到完整源码。

注意：

- 这不是不可破解的 DRM。脚本必须在用户电脑上解密后才能运行，因此专业逆向仍然可以还原。
- 目标是防止普通查看、误改和随手复制源码。
- 构建脚本不会覆盖旧的冻结分享包 `AppIconChanger.zip`。
- 后续维护请改源码目录，不要直接改受保护包。

## 生成原生 EXE 包

正式 EXE 构建不再由 PowerShell 生成 C#。运行：

```cmd
Build-Native.cmd
```

这会调用系统 .NET Framework MSBuild，直接编译 `AppIconChanger.Native.sln` 中的三个 C# 项目，并输出：

```text
Builds\AppIconChanger-Native
```

也可以把目标目录作为第一个参数传入：

```cmd
Build-Native.cmd C:\Temp\AppIconChanger-Native
```

原生包只包含三个可执行入口：

- `AppIconChanger.exe`：原生 WinForms 图形界面。
- `AppIconChanger-SelfTest.exe`：原生 C# Core 自检。
- `AppIconChanger-Updater.exe`：原生自身图标维护程序。

主 GUI、Updater 和 SelfTest 直接引用同一套 `NativeCore\*.cs`。正式源码中已删除脚本载荷、PowerShell 宿主搜索、脚本解包和脚本启动器；生产目录不含 `.ps1`。旧 `Build-ExePackage.ps1` 和脚本 CLI 仅作为迁移期对照基线，不是正式构建入口或运行依赖。自身图标更新和卸载后的目录清理也使用原生 helper 进程，不再借 `cmd.exe` 做延迟删除。

直接运行 `AppIconChanger-SelfTest.exe` 会逐项验证原生 Core 和 GUI 布局，并在 `%LOCALAPPDATA%\AppIconChanger\Diagnostics` 生成 `appiconchanger.native-selftest-report.v1` JSON 报告。报告包含通过、跳过、失败项、逐项耗时、OS/CLR/权限环境以及可复现命令；可用 `-ReportPath <路径>` 指定输出位置，或用 `-SkipGuiSelfTest` 只测 Core。

默认自检包含 `PowerShell-free native launch / 无 PowerShell 环境启动`，用于证明主程序在去除 PowerShell 相关 PATH 与模块路径后仍能完成原生 GUI/Core 自检，并且没有启动 PowerShell 或 cmd 后代进程。完整发布门禁要求 `ShellHostChildProcessGuardPassed=true`，跳过 GUI 自检时不会被判定为可发布。

构建时会把 `Resources\ProductIcon.ico` 嵌入三个 EXE 的资源，并把字体和授权文件复制到 `Resources`。主 GUI 窗口和任务栏图标直接属于 `AppIconChanger.exe`。

`AppIconChanger.exe -SelfTest` 会同时做原生 GUI 布局和字体清晰度检查：在 100%、125%、150%、200% 模拟缩放下确认关键输入框、按钮和标签没有明显截断或横向溢出；糖圆体只用于大号产品标题，小字号控件不得使用装饰字体或 Light 字重，主界面文字不低于 8.75pt，辅助文字对比度不得低于内部清晰度阈值。这个检查不能替代真实设备截图，但能提前拦住常见排版和字体退化。

注意：

- 这是原生免安装包，不是安装器。
- 构建机推荐安装 .NET Framework 4.8 Developer Pack；目标电脑只需要 Windows 自带的 .NET Framework 运行环境。
- 主 GUI 窗口属于 `AppIconChanger.exe`，任务栏默认读取本 EXE 图标资源；主 GUI 的稳定功能和自身图标维护均不调用本机 PowerShell。
- 构建脚本不会覆盖旧的冻结分享包。

## 生成版本化发布产物

发布候选构建使用纯 C#/MSBuild 入口：

```cmd
Build-Release-Native.cmd
```

也可以指定输出目录和版本号：

```cmd
Build-Release-Native.cmd C:\Temp\AppIconChanger-Releases 0.3.2-beta-localization-v1
```

每次构建都会生成独立时间戳，不覆盖旧产物：

- `AppIconChanger-Exe-版本-时间戳.zip`：原生免安装包。
- `AppIconChanger-Installer-版本-时间戳.zip`：原生安装器包。
- `AppIconChanger-Source-版本-时间戳.zip`：可独立重建的原生 C# 源码包，不包含旧 PowerShell 后端。
- `AppIconChanger-Release-版本-时间戳.json`：三个 ZIP 的字节数和 SHA256 清单。

构建会在生成清单前自动检查 ZIP 边界：EXE 包必须包含三个原生入口和授权文件，安装器包只能包含安装器，源码包必须包含可重建项目；EXE 包和安装器包中任何 `.ps1/.psm1/.psd1/.cmd/.bat/.vbs` 脚本入口、`.pdb/.dll` 调试或运行时残留、`obj` 或 `bin` 目录混入都会使发布构建失败。源码包允许 `.cmd` 构建入口，但仍拒绝 PowerShell 脚本和编译缓存。构建工具还会自动枚举全部生产运行 C# 源码并扫描 PowerShell 后台调用标记、直接 shell host 启动，以及把 `cmd.exe` / `powershell.exe` / `pwsh.exe` 先存入变量后再作为进程目标启动的别名写法。应用识别和诊断服务可以把这些名称当作“受保护宿主名称”读取，但禁止把它们作为后台执行器启动。

发布候选自检可用 `-SourcePackage <AppIconChanger-Source-*.zip>` 验证源码包独立重建：自检会把源码 ZIP 解到临时目录，直接调用 .NET Framework MSBuild 构建 `AppIconChanger.Native.proj` 的 `Package` 目标，并检查重建出的 EXE 包没有脚本后台、调试文件或 DLL 残留。这个验证不通过 PowerShell 或 cmd。再传入 `-ReleaseManifest <AppIconChanger-Release-*.json>` 时，自检会读取清单契约，并按清单中列出的 artifact 名称在同目录验证三个 ZIP 的字节数和 SHA256。

正式发布前仍需完成跨设备现场验收和人工确认；该命令只生成新的候选产物，不覆盖冻结包或当前安装。

## Microsoft Store / MSIX 独立发行线

Store 版使用独立构建入口，不覆盖传统 EXE、安装器、GitHub Release 或冻结包：

```powershell
.\Build-StoreMsix.ps1
```

该包只包含主 GUI、DPI 配置和资源，不包含传统安装器、Updater、SelfTest 或脚本。包身份会自动启用 `store-msix-safe`：不申请 UAC，不写入 Windows、Program Files、公共桌面/开始菜单，不修改签名 EXE、自身 EXE 或其他 MSIX/UWP 包。用户目录中的普通快捷方式、Chrome/Edge PWA 和安全的未签名便携应用仍可使用。

本地开发身份生成的 MSIX 不能直接提交 Partner Center。必须先预留应用名称，再使用 Partner Center 提供的精确 `Package/Identity/Name` 与 `Publisher` 重建。完整步骤、测试证书边界和提交阻断项见 `STORE_SUBMISSION_zh-CN.md`。

## 生成实验安装包

安装器构建同样不依赖 PowerShell。运行：

```cmd
Build-InstallerPackage.cmd
```

该兼容入口会直接转交 `Build-Installer-Native.cmd`，由 MSBuild 编译原生 GUI、原生构建工具和原生安装器。构建工具先生成 ZIP 载荷，再将其作为 `AppIconChanger.Payload.zip` 资源嵌入安装器，不生成 Base64 C# 源码，也不启动 PowerShell。旧 `Build-InstallerPackage.ps1` 即使被手动调用，也会先拒绝包含脚本、调试文件、DLL 或 `bin/obj` 的非原生生产包目录，避免误打出带旧后台残留的安装器。

开发者做自动化安装验收时可使用 `/testisolated`，但必须同时指定 `/dir=`、`/desktopdir=` 和 `/startmenudir=`。隔离模式不会写入或删除当前用户卸载项，适合在不影响现有安装的情况下测试安装、快捷方式和卸载；普通用户安装不要使用该参数。

默认输出位于：

```text
Builds\AppIconChanger-Native
Builds\AppIconChanger-Installer-Native\AppIconChangerSetup.exe
```

安装器入口：

```text
AppIconChangerSetup.exe
```

默认安装到当前用户目录：

```text
%LOCALAPPDATA%\Programs\AppIconChanger
```

安装后会创建桌面快捷方式、开始菜单文件夹和当前用户卸载项。`Build-Installer-Native.cmd` 默认生成未签名验收安装器；公开候选必须通过传统 `Build-Release-Signed.cmd` 或 Artifact Signing 手动工作流完成 Authenticode 签名。构建脚本不会覆盖旧冻结包，也不会修改当前已安装版本。

安装器支持从资源管理器 ZIP 临时目录产生的只读副本直接启动。安装载荷、卸载器和清单会先进入安装目录内的同盘暂存区，安装器会清除复制传播的只读属性，并在修改前预检查全部旧目标；切换过程中任何一步失败都会按相反顺序恢复原文件和原属性。错误弹窗中的 `Failure ID` 会区分目标被占用、已完整回滚和回滚不完整；只有回滚不完整时才保留并显示恢复备份目录。

安装器、卸载器和快捷方式同样使用 `Resources\ProductIcon.ico` 编译出的 EXE 图标。安装完成后会通知 Windows 刷新 Shell 图标缓存；如果仍看到旧图标，刷新桌面或注销后会更新。

GUI 窗口和任务栏图标主要来自 `AppIconChanger.exe` 自身的 EXE 图标资源。安装目录仍会保留 `Resources\ProductIcon.ico`，用于窗口图标、快捷方式、安装器、卸载器和自身换图标流程保持一致。

## 问题包和回归用例

遇到失败时，优先在 GUI 中点击 `问题包`。原生问题包使用 `appiconchanger.issue.v2`，包含 `diagnostics.txt`、`recent-log.txt`、`manifest.json`、`failure-summary.json` 和 `regression-case.json`；写入后会立即重新打开并校验全部必要条目，界面显示字节数与 SHA256，并在 `%LOCALAPPDATA%\AppIconChanger\LastIssuePackageReceipt.json` 保存最近一次导出回执。它不会复制用户图片、EXE、快捷方式或应用私有数据。

预检查和诊断里的 `Unified Detection` 现在会输出机制目录字段：`MechanismRule`、`MechanismStableStrategy`、`MechanismDisabledReason`、`MechanismRollback` 和 `MechanismUpdateRisk`。这些字段把每类应用的识别特征、推荐策略、禁用原因、回滚路径和更新风险固定下来，便于后续把真实失败转成可重放回归用例。

当前原生失败分类器会识别：`protected-host`、`permission-required`、`file-in-use`、`no-standard-icon-resource`、`invalid-image`、`path-missing`、`icon-cache-stale` 和 `unclassified`。每个 ID 都会生成中英双语建议，例如只改快捷方式、同意一次原生 UAC、关闭托盘进程、改用运行时资产或重新固定任务栏图标。

`failure-summary.json` 使用 `appiconchanger.failure-summary.v1`，记录主失败 ID、全部失败 ID、下一步建议、失败操作、应用类型、风险、目标路径、权限状态和隐私标记。`regression-case.json` 使用 `appiconchanger.regression-case.v1`，只保留应用类型、扩展名、期望策略、失败 ID 和期望建议，不保留原始路径或文件内容。

GUI 里的失败弹窗会调用同一套原生失败分类器，给出结构化信息：执行步骤、失败对象、图片路径、是否管理员、识别类型、风险等级、推荐方案、禁用原因、失败原因、失败分类 ID 和建议下一步。这样即使只截图弹窗，也能看出大致问题，并且与问题包、回归用例使用同一套规则。

如果只是需要把当前界面日志发给别人排查，可以在日志区域点击 `复制完整日志`。每条日志包含时间和操作编号；导出头使用 `CurrentContextAtExport` 明确当前识别结果只是导出时快照，不会错误套用到更早的操作。复制内容还包含工具版本、当前机制风险、操作风险、签名状态、推荐项、禁用项和完整 GUI 日志正文；不会复制用户图片或应用文件内容。

开发或维护时，在 GUI 点击 `问题包→回归`，选择新的原生问题包和输出目录。工具会生成独立 `case.json` 与说明文件，并在写入前验证 `containsRawPath=false`、`containsUserFileContent=false`。生成后会立即执行一次原生重放校验；该转换与重放过程都由 C# Core 完成，不需要 PowerShell。

批量重放已保存的回归用例：

```cmd
AppIconChanger-SelfTest.exe -RegressionCases "C:\path\to\regression-cases" -ReportPath "C:\path\to\replay-report.json"
```

目录模式会递归读取 `case.json`，单次最多 500 个；也可以直接传入一个 `case.json`。重放会核对 schema、隐私边界、应用类型策略、备份预期和失败建议，任一旧用例与当前行为不一致都会使 self-test 失败。

`AppIconChanger-SelfTest.exe` 会用权限错误、系统宿主和任务栏缓存组合样例验证多标签分类，再实际导出问题包、转换并批量重放回归用例、拒绝故意篡改的期望，并检查脱敏边界。每次扩展失败类型时应同时增加这里的 fixture。

## 备份管理和清理

每次增强修改都会先创建备份。EXE 类备份使用 `appiconchanger.backup.v2`，在 `backup-info.txt` 中记录操作 ID、修改前后 SHA256、签名状态、签名者、验证结论、目标 EXE、快捷方式和运行时资产状态；读取器继续兼容旧 `backup.v1`。应用成功前会重新读取 EXE 图标资源、ICO、快捷方式和运行时资产；回滚成功前会核对选中备份的 EXE 哈希和签名状态。self-test 会校验 EXE / shortcut-only / Squirrel / PWA 备份的必填字段，避免回滚列表和诊断包读到不完整记录。

备份列表和“预览/清理旧备份”使用同一套 `backup-info.txt` 摘要读取逻辑。`runtime` 筛选会同时识别 `runtime-assets-info.txt` 和 `Runtime asset sync: enabled`，避免只因为旧备份没有单独资产清单文件就漏掉运行时资产备份。

`shortcut-only` 回滚只接受明确写有 `Backup type: shortcut-only` 的备份目录，并拒绝夹带 `.exe` 文件的目录。这样系统启动器、WSL、浏览器宿主和旧事故备份不会被误当成 EXE 回滚；快捷方式回滚只恢复 `.lnk`。

PWA 回滚只接受明确写有 `Backup type: pwa`、匹配当前 `App kind`、`PWA app id`、Web Applications 目录和源图标路径的备份目录，并拒绝夹带 `.exe` 文件的目录。Chrome / Edge 浏览器宿主和 `chrome_proxy.exe` / `msedge_proxy.exe` 不属于回滚范围。

Squirrel / Electron 回滚只接受明确写有 `Backup type: squirrel`、匹配当前 `app-*` 真实 EXE、快捷方式和根目录 `.ico` 的备份目录。`Update.exe` 只是启动器，不能作为回滚目标；如果备份目录夹带 `Update.exe`，或把 `Squirrel root icon target` 指向非 `.ico` 文件，原生核心会拒绝该备份。

对于旧版误写到 `C:\Windows\System32\AppIconChanger_Backups` 等系统宿主目录旁的事故备份，原生 GUI 会在刷新备份列表或回滚系统启动器快捷方式时自动识别。工具只读取旧 `backup-info.txt`，在 `%LOCALAPPDATA%` 的安全目录重建带旧 `IconLocation` 的 shortcut-only 备份；旧目录中的 EXE 不会被复制、覆盖或恢复。迁移可重复执行，不会产生重复备份。

GUI 的 `备份管理` 支持：

- 按类型筛选：全部、EXE、仅快捷方式、PWA、Squirrel、MSIX/UWP、包含运行时资产。
- 列表显示：备份时间、备份类型、应用类型、风险等级、目标 EXE、快捷方式、运行时资产和备份路径。
- 切换筛选类型时自动刷新当前目标的备份列表。
- 回滚最近备份。
- 回滚选中备份。
- 预览清理旧备份。
- 清理旧备份，默认保留最新 10 个。

生产版通过原生 GUI 完成备份筛选、回滚和清理，不调用 PowerShell。源码根目录中的旧 `.ps1` 只作为开发期历史回归参考，不进入原生 EXE 包、安装包或发布源码包。

清理逻辑只删除当前应用备份根目录下已经识别为 AppIconChanger 备份记录的子文件夹，不会删除用户图片、目标 EXE 或普通应用数据。

## 更换本工具自己的图标

安装版 GUI 里可以在 `图片或 ICO` 选择新图片，然后点击 `更换本工具图标`。

这个功能不是让正在运行的主程序强行修改自己，而是：

```text
AppIconChanger.exe 发起请求
关闭当前窗口
AppIconChanger-Updater.exe 等待主程序退出
临时复制一个原生 C# worker，替换主程序、自检、诊断、命令行入口、Updater、卸载器的 EXE 图标资源
重建桌面和开始菜单快捷方式
刷新 Windows 图标缓存
重新打开 AppIconChanger.exe
```

更新前会在安装目录创建整包备份：

```text
AppIconChanger_SelfIconBackups\yyyyMMdd-HHmmss
```

如果 Windows 仍短时间显示旧图标，刷新桌面或重启资源管理器即可。

## 图标文件保存位置

基础模式生成的 `.ico` 会保存在当前用户的稳定目录：

```text
%LOCALAPPDATA%\AppIconChanger\Icons
```

删除桌面上的工具包不会影响已经设置好的快捷方式图标。不要删除这个数据目录，否则快捷方式里记录的图标路径会失效。

高级模式会在目标 EXE 原目录旁创建备份：

```text
AppIconChanger_Backups\yyyyMMdd-HHmmss
```

## 支持的图片

推荐使用正方形：

- `.png`
- `.jpg`
- `.jpeg`

也支持 Windows 能读取的 `.bmp`、`.gif`、`.tif`、`.tiff`。如果选择 `.ico`，工具会检查它是不是真正的 Windows ICO；不能把 `.png` 或 `.jpg` 直接改名成 `.ico`。

## 管理员权限

公共桌面、系统开始菜单、Program Files 等位置通常需要管理员权限。GUI 检测或执行失败时，会弹出 Windows 原生 UAC 询问。确认后只让管理员子进程执行当前操作，日志会回写到原窗口，不需要重新打开一个管理员版 GUI。

如果用户取消 UAC，本次操作会停止，不会半途继续修改。

## 预检查

`预检查` 不改文件，只输出计划：

- 输入的是 `.lnk` 还是 `EXE`。
- 解析出的真实 EXE。
- 将修改的快捷方式。
- 备份目录。
- 图片文件头检测结果。
- 是否可能需要管理员权限。
- 是否会修改 EXE 图标资源。
- 是否会同步运行时资产。
- EXE 的 Authenticode 状态、签名者和本次操作风险。
- 风险结论。

原生命令行可以执行识别并把结果写入文本：

```cmd
AppIconChanger.exe --native-detect --input "C:\Path\App.lnk" --scan-depth shallow --result "C:\Path\detection.txt"
```

完整“预检查”仍建议使用 GUI，因为它还会结合当前勾选项显示将修改范围、权限和风险结论。

## 应用所选方案

基础模式只支持 `.lnk`：

```cmd
Change-App-Icon.cmd "C:\Path\App.lnk" "C:\Path\avatar.png"
```

增强模式用于任务栏 / Alt+Tab 图标不同步的情况：

```cmd
Patch-Exe-Icon.cmd "C:\Path\App.lnk" "C:\Path\avatar.png" -NoDialogs -Force
```

GUI 里只要勾选 `同步 EXE 图标资源` 或 `同步运行时图标资产`，就会自动勾选并锁定 `刷新 Windows 图标缓存`。这是稳定性要求：部分应用会把 `.lnk` 的 `IconLocation` 写回 `,0`，此时桌面会重新读取目标 EXE 图标；如果缓存不刷新，Explorer 可能继续显示旧图标，看起来像回滚。

如果还要同步运行时图标资产：

```cmd
powershell -ExecutionPolicy Bypass -File Patch-Exe-Icon.ps1 "C:\Path\App.lnk" "C:\Path\avatar.png" -NoDialogs -Force -PatchRuntimeAssets
```

运行时图标资产默认只识别高置信度目标：

- Flutter 的 `data\flutter_assets\assets\images\icon*`
- EXE 同目录下的 `.ico`，例如部分 .NET/WPF 应用的 `EXAM.ICO`

不会批量替换普通业务图片或 logo，避免误伤应用内容。

需要覆盖 Electron/Squirrel、PWA 或更多运行时图标时，可以勾选 `实验覆盖：扫描更多运行时图标资产`：

- 浅：只扫描 `app.ico`、`icon*`、`logo*`、`tray*`、`window*` 等命名白名单。
- 中：在 `resources`、`assets`、`public`、`images`、`img`、`static` 等常见目录浅层扫描。
- 深：递归扫描候选目录，风险最高，只建议测试机或可回滚应用使用。

MSIX / UWP / Microsoft Store 应用当前只做识别和诊断，不修改 `WindowsApps`、Manifest 或视觉资产，也不会启动 PowerShell 兼容后端。

高级模式会修改程序 EXE 图标资源，风险更高：

- 可能让软件签名失效。
- 软件更新后可能覆盖修改。
- 程序正在运行时需要先关闭。
- 受保护目录通常需要管理员权限。

如果目标 EXE 带有嵌入式签名，操作风险会提升为 `elevated`。应用前会显示签名状态、签名者和备份位置，默认选择“取消”；继续修改会使第三方签名失效，工具不会也不能替发布者重新签名。

默认稳定路径和当前原生实验入口都不修改 UWP / MSIX / Microsoft Store 应用；只输出识别证据、禁用原因和风险说明，不做绕过签名或强改系统应用。

## 备份管理与回滚

GUI 里可以：

- `回滚最近备份`
- 展开 `备份管理：选择旧备份`
- `刷新备份列表`
- `回滚选中备份`

备份列表会显示备份时间、备份类型、应用类型、风险等级、目标 EXE、快捷方式、运行时资产和备份路径。列表为空时，仍可手动选择备份 EXE、`backup-info.txt` 或备份文件夹。

生产版的最近备份、选中备份和手动备份入口均由原生 C# GUI 调用同一 Core 服务。安装版不会搜索、释放或启动 `powershell.exe` / `pwsh.exe`，也不会用 `cmd.exe` 承载后台流程。

回滚前会先保存当前 EXE；如果备份记录里包含快捷方式图标或运行时资产，也会一起恢复。恢复后必须通过 EXE SHA256、签名状态、快捷方式和运行时资产校验，否则会恢复回滚前状态并报告失败。

## 导出诊断信息

遇到不确定的问题时，点击 `导出诊断信息`。诊断文本默认输出到桌面，内容包括：

- Windows 版本。
- PowerShell 路径和版本，仅用于旧脚本诊断；正式 GUI/Core 不把它当后台。
- 是否管理员。
- 工具版本。
- 当前日志。
- 输入路径。
- 解析出的真实 EXE。
- 备份目录摘要。
- 图片文件头检测结果。
- 运行时资产扫描结果。

诊断信息不包含用户图片或 EXE 的文件内容，只记录路径、状态和检测摘要。

下面的脚本命令只用于源码调试和旧回归基线，不属于安装版后台：

```cmd
powershell -ExecutionPolicy Bypass -File AppIconChanger-Diagnostics.ps1 -ApplicationPath "C:\Path\App.lnk" -ImagePath "C:\Path\avatar.png"
```

## PowerShell 边界

原生 EXE 包和安装版不搜索、不选择也不启动 PowerShell。GUI 中的诊断、修改、备份、回滚和自身图标维护都由 C# Core 完成。

源码目录仍保留旧 `.ps1`、`.cmd` 和 `Resolve-PowerShellHost.cmd`，用于对照测试、历史兼容和开发者诊断。删除这些开发脚本不会影响已经构建出的原生生产包。

## 如果图标没有立刻刷新

先右键桌面选择“刷新”。如果任务栏图标没变，取消固定后重新固定。必要时注销再登录。

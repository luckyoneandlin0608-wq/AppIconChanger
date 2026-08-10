# AppIconChanger 原生 Core 迁移

## 目标

安装版不依赖 `powershell.exe` 或 `pwsh.exe`。PowerShell 脚本只保留为开发期回归基线，不再是生产后台，也不能继续承载新增核心能力。

## 长期运行时边界

后续如果继续往“正常 Windows 应用 / 可分发桌面软件”推进，PowerShell 不能再作为后台、兼容层或失败兜底。允许存在的外部进程只能是经过账本登记的原生用途，例如：

- 本产品 EXE 以 `runas` 重新启动以申请 UAC。
- 自身图标更新 worker 在主进程退出后执行受限事务。
- 安装器 / 卸载器执行文件复制、快捷方式和卸载项维护。
- `explorer.exe` 仅用于打开输出目录。
- `ie4uinit.exe` 仅用于 Windows 图标缓存刷新。

新增能力必须优先落到 C# / Win32 API / COM：

- `.lnk` 使用 Shell Link COM。
- EXE 图标使用 Win32 resource API。
- 缓存刷新使用 Shell API 和受审计系统工具。
- 备份、回滚、诊断、现场证据和问题包使用 `NativeCore`。

任何重新引入 `powershell.exe`、`pwsh.exe`、`cmd.exe` 作为生产后台的改动，都必须被构建门禁和 self-test 拒绝。

## 当前阶段

Phase 1 已建立独立的 `NativeCore\NativeShortcutService.cs`，并接入原生 WinForms 主程序：

- 普通 `.lnk` 的图片读取和多尺寸 ICO 生成由 C# 完成。
- 快捷方式 `IconLocation` 通过 Windows `WScript.Shell` COM 接口写入。
- 图标缓存通知通过 `ie4uinit.exe` 和 `SHChangeNotify` 完成。
- 公共桌面等受保护路径通过再次启动 `AppIconChanger.exe` 并申请 UAC 完成，不启动 PowerShell。
- `AppIconChanger.exe --native-core-selftest` 可独立验证 ICO 和快捷方式写入链路。

当前生产链路已全部迁移到原生 C#。MSIX/UWP 仅保留识别、诊断和明确拒绝，不调用旧脚本兼容后端。

Phase 2 已新增 `NativeCore\NativeAppDetectionService.cs`：

- 原生识别普通 `.lnk`、直接 EXE、Windows 系统启动器、WSL/Ollama、Squirrel、Chrome/Edge PWA、Flutter 和命名白名单图标资产。
- 原生生成应用类型、风险等级、推荐方案、禁用项、证据和备份根目录。
- GUI 只使用原生识别；原生规则无法确认的目标会停止修改并输出诊断，不回退脚本后端。
- 原生自测用临时 fixture 覆盖标准 EXE、普通快捷方式、系统启动器、Squirrel、PWA 和 Flutter。

Phase 3 已完成快捷方式备份与回滚的原生事务：

- 普通 `.lnk` 和 WSL/system launcher 在修改前复制完整快捷方式并写入 `appiconchanger.backup.v1` 格式的 `backup-info.txt`。
- 备份记录应用类型、风险、目标、原 `IconLocation`、源图片路径和回滚范围，但不保存用户图片内容。
- “回滚最近备份”和“回滚选中备份”可直接由 C# 恢复 `.lnk`；回滚前会再次保存当前快捷方式。
- 公共桌面等受保护路径通过 `AppIconChanger.exe --native-shortcut-restore` 申请原生 UAC。
- system launcher 回滚明确为 `shortcut-only`，不会读取、覆盖或备份 `wsl.exe`、`cmd.exe`、PowerShell 等系统宿主。

Phase 4 已完成 Chrome/Edge PWA 原生事务：

- `NativeCore\NativePwaService.cs` 识别 `chrome_proxy.exe` / `msedge_proxy.exe` 与 `--app-id`。
- 应用时同步 Web Applications 源 ICO、16 字节二进制 `.ico.md5`、桌面快捷方式和内部快捷方式。
- 修改前写入 `Backup type: pwa` 备份；失败时自动恢复原状态，回滚前也会再次保存当前状态。
- 浏览器共享宿主 EXE 永远不进入修改或回滚范围。
- GUI、原生 UAC 自启动和 CLI 都调用同一 C# Core；Chrome/Edge fixture 已覆盖应用、备份、MD5 和回滚。

Phase 5 已完成标准 EXE 与运行时资产原生事务：

- `NativeCore\NativeExeIconService.cs` 通过 Win32 `BeginUpdateResource` / `UpdateResource` 修改标准 group icon 资源。
- 修改前备份完整 EXE、完整快捷方式、Squirrel 根图标和运行时图标资产；失败时自动恢复，回滚前再次保存当前状态。
- 稳定扫描覆盖 Flutter `icon*.ico/png` 和 EXE 同目录 `.ico`；实验浅/中/深扫描仍按白名单与用户选择分层。
- PNG 资产直接从用户源图中心裁剪并保持目标文件原宽高，避免依赖不稳定的 ICO 反解码。
- 原生 fixture 覆盖 EXE 字节哈希变化、矩形 PNG、运行时 ICO、事务失败恢复和逐字节回滚。
- GUI、原生 UAC 自启动和 CLI 共用同一服务；MSIX/UWP 仅诊断，不进入修改链路。

Phase 6 已完成主 GUI 的诊断、维护和自身图标更新原生化：

- `NativeDiagnosticsService.cs` 原生导出诊断文本与脱敏问题包。
- `NativeBackupMaintenanceService.cs` 原生预览和清理已验证的备份目录。
- `NativeSelfIconUpdaterService.cs` 使用临时原生 worker，在主程序退出后事务备份并修改安装目录 EXE 图标资源。
- `AppIconChanger.exe` 源码中已删除脚本载荷、解密、PowerShell 宿主搜索和脚本启动器。
- 默认生产包只输出原生 GUI、原生自检和原生更新器；旧开发者 CLI 必须显式使用 `-IncludeLegacyTools` 才会进入构建目录。
- MSIX/UWP 当前只诊断和解释，不在主 GUI 中回退到 PowerShell 强改。

Phase 7 已完成源码与构建系统原生化：

- `AppIconChanger.Native.sln` 包含 GUI、SelfTest、Updater、Installer 和 BuildTools 五个标准 C# 项目。
- 运行程序直接编译共享的 `NativeCore\*.cs`，不再由大型 PowerShell 字符串生成 C#。
- `Build-Native.cmd` 直接调用系统 MSBuild 和 `AppIconChanger.Native.proj` 生成生产目录。
- 顶层 MSBuild 会为每次构建生成独立 `BuildInstanceId`，并把中间文件写入 `obj\NativeBuild\<配置>\<实例>`，避免并行构建争抢项目本地 `obj\Release`、PDB 或缓存文件。
- `Clean-NativeBuild.cmd` 只清理源码目录内的原生中间目录和旧项目 `obj` 缓存，不删除 `Builds`、版本化 release ZIP、冻结包或已安装目录。
- 生产包固定只复制三个 EXE、文档、产品图标和字体授权，不复制 PDB、脚本或系统程序集。
- 旧 `Build-ExePackage.ps1` 只保留作迁移期兼容和历史对照，不再是生产源码入口。

Phase 8 已完成安装器构建链原生化：

- `NativeBuildTools\AppIconChanger.BuildTools.csproj` 负责生成确定性 ZIP 载荷。
- `NativeInstaller\AppIconChanger.Installer.csproj` 将载荷作为 `AppIconChanger.Payload.zip` 嵌入，不再把包内容转换为 Base64 C# 数组。
- `Build-Installer-Native.cmd` 调用 `AppIconChanger.Native.proj` 的 `Installer` 目标，构建过程不搜索或启动 PowerShell。
- `Build-InstallerPackage.cmd` 保留为兼容文件名，但已直接转交原生构建入口。
- 旧 `Build-InstallerPackage.ps1` 仅保留作迁移期历史基线，不是生产构建入口；若被手动调用，会拒绝包含脚本、调试文件、DLL 或 `bin/obj` 的非原生生产包目录。

Phase 9 已完成分发包自检报告原生化：

- `AppIconChanger-SelfTest.exe` 独立执行每个 C# Core fixture，并继续执行主 GUI 布局自检。
- 原生自检默认输出 JSON 报告，记录通过、跳过、失败、耗时、系统环境、权限状态和复现命令。
- 报告明确写入 `RuntimeBackend: native-csharp`、`CoreRuntime: NativeCore`、`PowerShellBackendAllowed: false`、`PowerShellRequired: false`，并在顶层写入 `PowerShellChildProcessGuardPassed`；生成和读取报告不需要 PowerShell。
- 默认自检额外启动一次临时剥离 PowerShell PATH 与 `PSModulePath` 的 `AppIconChanger.exe -SelfTest`，并监控该进程树中是否出现 PowerShell 宿主后代进程，用运行证据证明主 GUI/Core 不依赖 PowerShell 后台。完整发布门禁必须看到 `PowerShellChildProcessGuardPassed=true`。
- `-InstallerPath` 会原生执行隔离安装、快捷方式与图标位置检查、已安装版自检、注册表不变检查和静默卸载，不调用外部验收脚本。

Phase 10 已完成版本化分发构建：

- `Build-Release-Native.cmd` 通过 MSBuild 一次生成 EXE、安装器和原生源码三条发布线。
- 所有 ZIP 文件名包含版本号和时间戳，不覆盖冻结包或旧候选包。
- `AppIconChanger.BuildTools.exe` 原生计算 SHA256，并输出 `appiconchanger.release-manifest.v1` 清单；清单写入 `RuntimeBackend=native-csharp`、`CoreRuntime=NativeCore`、`PowerShellBackendAllowed=false`、`PowerShellRequired=false`、`RuntimeBoundary` 和 `FieldEvidenceRequirements`，把禁止 PowerShell/cmd 后台、允许的原生子进程用途、允许的子进程可执行名和 `AllowedProductionChildProcessLedger`，以及发布前必须补齐的现场证据矩阵变成机器可读契约。构建随后运行 `verify-manifest`，反向校验清单字段、三个 ZIP 的字节数和 SHA256，避免生成过期或误报可发布的清单。
- 原生源码包只包含 C#、项目文件、资源和文档，不包含 PowerShell 后端、编译缓存或二进制产物，并可在独立目录重建。
- 生成清单前自动验证三类 ZIP 边界，并自动枚举全部生产运行 C# 源码扫描 PowerShell 后台标记；检测到脚本、调试文件、构建目录、直接宿主调用，或把 shell host 路径先存入变量再作为进程目标启动时立即终止发布。任何包含 `Process.Start` 或 `ProcessStartInfo` 的生产运行源码都必须进入子进程账本并包含用途标记，未登记的新外部进程调用会终止发布。扫描范围覆盖 GUI、NativeCore、Updater、Installer 和生产包内的 SelfTest；SelfTest 允许为了审计提到 `.ps1` 扩展名，但不能启动 PowerShell/cmd 宿主。应用识别和诊断服务只能检查 PowerShell 宿主名称，且验证器明确禁止这些服务启动进程。

Phase 11 已完成问题包到回归用例的原生闭环：

- `NativeIssueWorkflowService.cs` 原生分类权限、文件占用、标准图标资源、系统宿主、缓存、路径和图片格式问题，并生成中英双语建议。
- `appiconchanger.issue.v2` 问题包包含诊断、最近日志、失败摘要和脱敏回归元数据，不复制用户文件内容。
- GUI“问题包→回归”把问题包转换为独立 `case.json`，拒绝缺少隐私边界标记的输入，并立即运行一次原生重放校验；SelfTest 的 `-RegressionCases` 可批量重放文件或目录。
- 原生 self-test 覆盖多标签分类、问题包结构、回归转换和原始路径泄漏检查。

Phase 12 已完成现场验收报告原生化：

- `NativeFieldEvidenceService.cs` 生成 `appiconchanger.field-evidence.v1` JSON 与 Markdown，不依赖旧现场测试脚本。
- 报告覆盖六类真实应用与 100/125/150/200% DPI 矩阵，记录匿名设备 ID、OS、权限、EXE SHA256 和识别结果。
- GUI“现场验收”按匿名设备 ID 更新同一份报告，自动记录当前 DPI，并跨次保留已观察应用类别；完整目标路径默认替换为路径指纹。
- 原生 self-test 验证报告结构、矩阵数量、跨次累计、Markdown 输出和路径隐私边界。

Phase 13 已完成旧版系统宿主事故备份迁移原生化：

- `NativeShortcutService.MigrateLegacySystemLauncherBackups` 只读取旧备份元数据，并在本地安全目录重建 shortcut-only `.lnk`。
- 迁移不会复制、覆盖或恢复旧目录中的系统 EXE，且拒绝把迁移结果写回受保护 Windows 路径。
- GUI 刷新备份和回滚系统启动器时自动迁移，手动选择旧目录时会映射到安全迁移结果。
- 原生 self-test 验证旧 EXE 未复制、旧 `IconLocation` 可恢复、备份格式有效且重复迁移幂等。

Phase 14 已完成备份管理和失败呈现收口：

- 备份列表统一解析 `backup-info.txt`，显示时间、备份类型、应用类型、风险等级、目标 EXE、快捷方式、运行时资产和路径。
- 类型筛选变更后自动刷新；损坏或过大的元数据只记录警告并跳过，不进入回滚候选。
- 主 GUI、原生更新器和原生安装器的用户错误弹窗统一显示失败对象、管理员状态、原因和建议，不再直接展示原始堆栈。
- 完整异常仍写入命令行或故障日志，便于诊断，不影响普通用户界面。

Phase 15 已完成原生发布就绪门禁：

- `AppIconChanger-SelfTest.exe` 直接接收 `-InstallerPath`、`-SourcePackage`、`-RegressionCases`、`-FieldEvidencePath` 和 `-RequireFieldEvidence`，不再由 PowerShell 验收脚本编排。
- `-SourcePackage` 会解压源码 ZIP 到临时目录，直接调用 MSBuild 重建原生 EXE 包，并检查重建产物没有脚本后台、调试文件或 DLL 残留；该验证不通过 PowerShell 或 cmd。
- `-MergeFieldEvidence` 和 `-ValidateFieldEvidence` 用同一个原生自检程序合并、校验多台设备的现场报告。
- JSON 报告区分 `MachineReady`、`InstallerValidated`、`SourcePackageValidated`、`RegressionCasesValidated`、`FieldEvidenceReady`、`ReleaseReady` 和 `ReadyToPublish`。
- 本机自测通过但缺少 Windows 10/11、六类真实应用或 100/125/150/200 DPI 外部现场证据时，报告必须保留 `ReadyToPublish: false` 并列出 `MissingEvidence` 与 `NextActions`。
- 原生自测已覆盖 Chrome/Edge PWA 和 Squirrel 的修改、备份、精确回滚事务，以及伪装 ICO、损坏 PNG、中文、日文、空格和较长路径。
- `Test-AppIconChangerGoalCoverage.ps1` 只做源码仓库开发审计，P0-P9 证据已全部绑定到生产 C# 源码；它不进入发布包，也不是运行依赖。

Phase 16 已完成现场证据门禁 GUI 化：

- 主 GUI 新增 `合并证据` 和 `校验证据`，普通内测用户可直接选择现场报告文件夹或 JSON，不需要打开命令行。
- GUI 入口调用同一个 `NativeFieldEvidenceService.Merge` 和 `TryValidateReleaseEvidence`，与 `AppIconChanger-SelfTest.exe -MergeFieldEvidence/-ValidateFieldEvidence` 共用一套 C# Core。
- 现场证据缺失被显示为警告和具体缺口，不作为程序异常；只有文件损坏、schema 不支持或没有有效报告时才进入错误弹窗。

## 迁移顺序

1. 原生快捷方式服务：普通 `.lnk`、ICO 转换、缓存通知、UAC。
2. 原生应用识别：标准 EXE、系统启动器、Squirrel、Chrome/Edge PWA、Flutter。（已完成第一版）
3. 原生备份清单与回滚事务。（快捷方式、PWA、EXE 和运行时资产已完成）
4. 原生 PE group icon 资源读写，完成 EXE 图标替换。（已完成）
5. 原生运行时资产扫描和替换。（已完成）
6. 原生诊断导出、备份维护和自身图标更新。（已完成）
7. 将开发者验收 CLI 移出生产包，并把正式构建迁移为标准 C# 项目。（已完成）
8. 将安装器和载荷构建迁移到标准 C# 项目与 MSBuild。（已完成）
9. 将分发包自检与结构化报告迁移为原生 C#。（已完成）
10. 建立版本化 EXE、安装器、源码三线发布与 SHA256 清单。（已完成）
11. 将问题包、失败分类和回归用例转换迁移为原生闭环。（已完成）
12. 将跨设备、真实应用和 DPI 现场验收模板迁移为原生报告。（已完成）
13. 将旧版系统宿主事故备份的安全迁移纳入原生 Core。（已完成）
14. 统一原生备份列表、筛选、清理和中英双语失败呈现。（已完成）
15. 将发布就绪、安装器、回归与现场证据门禁收口到原生 SelfTest。（已完成）
16. 将现场证据合并与校验接入原生 GUI，降低跨设备内测门槛。（已完成）

旧脚本 fixture 只作为开发期历史回归基线。新增生产能力必须进入 C# Core，不能再新增 PowerShell 运行路径。

## 完成标准

- 在 PATH、WindowsPowerShell 和 PowerShell 7 均不可用的测试环境中，安装版仍能启动并完成全部稳定功能。
- `AppIconChanger-SelfTest.exe` 必须包含并通过 `PowerShell-free native launch / 无 PowerShell 环境启动`，且该测试会拒绝 PowerShell 宿主后代进程，并写入 `PowerShellChildProcessGuardPassed=true`。
- 主程序不释放 `.ps1` 到临时目录，不创建 PowerShell 子进程。
- UAC 只启动签名主体相同的 `AppIconChanger.exe` 辅助命令。
- CLI、GUI 和自测共用同一个 C# Core，不复制业务逻辑。
- 发布构建自动拒绝生产 EXE/安装器包中的 `.ps1/.psm1/.psd1/.cmd/.bat/.vbs` 脚本入口、PowerShell 宿主调用标记或调试/构建产物。

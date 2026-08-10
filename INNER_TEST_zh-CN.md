# AppIconChanger 稳定内测说明

当前内测包固定为：

```text
%USERPROFILE%\Desktop\AppIconChanger-Exe-20260611-145018.zip
```

内测期间不要覆盖这个 zip，也不要替换旧冻结包 `AppIconChanger.zip`。如果发现问题，先记录诊断和复现步骤，再决定是否修源码并重新生成新的时间戳包。

## 测试顺序

1. 解压 `AppIconChanger-Exe-20260611-145018.zip`。
2. 先运行 `AppIconChanger-SelfTest.exe`。
3. 再运行 `AppIconChanger.exe` 做真实应用测试。
4. 如果遇到失败，先点击 `导出诊断信息`，再截图。
5. 测试结束后运行源码目录里的 `Export-InnerTestReport.cmd` 生成记录。
6. 做跨设备或真实应用验收时，再运行 `New-AppIconChangerFieldTestReport.cmd` 生成现场测试矩阵。

## 必测场景

- 基础安全测试：普通桌面 `.lnk` + PNG/JPG，只改快捷方式图标并刷新缓存。
- 增强稳定测试：`.lnk -> EXE`，勾选 `同步 EXE 图标资源` 和 `刷新 Windows 图标缓存`。
- 运行时资产测试：小黑课堂场景，预检查应识别 `C:\allapp\xiaoheiclass\EXAM.ICO`。
- iKuuuVPN 测试：检查桌面图标、任务栏图标、托盘或小任务框是否一致。
- 绿色软件测试：选择一个不在 Program Files 的普通 EXE。
- 受保护目录测试：选择一个 Program Files 或公共桌面快捷方式，确认 UAC 行为。
- 回滚测试：至少测试一次 `回滚最近备份`。
- 诊断测试：至少导出一次诊断文本。

## 跨设备记录

每台电脑记录这些信息：

- Windows 版本和版本号。
- 是否安装 PowerShell 7。
- 是否普通用户权限运行。
- 是否出现 Defender / SmartScreen 提示。
- 是否需要管理员权限。
- `AppIconChanger-SelfTest.exe` 是否通过。
- 真实应用测试是否通过。
- 失败截图路径。
- 诊断文本路径。

## 失败处理规则

- 不直接扩大功能范围；先判断是 bug、权限限制、Windows 缓存、应用自恢复机制，还是不支持的应用类型。
- 如果是 bug，优先修稳定性和提示文案，不做 UI 大改。
- 如果是应用自恢复 `.lnk` 或缓存问题，优先用诊断解释原因。
- 如果是 UWP / MSIX / Microsoft Store 应用，记录为不支持，不尝试强改。
- 如果 Defender / SmartScreen 提示明显影响使用，后续再评估代码签名或安装包。

## 通过标准

- 至少 3 个环境能启动 EXE 包。
- 每个环境 `AppIconChanger-SelfTest.exe` 通过或失败原因明确。
- 基础 `.lnk` 图标修改稳定。
- 增强模式的任务栏图标行为可解释。
- 回滚最近备份和诊断导出可用。
- 没有误删、误改非目标文件的问题。
- 旧冻结包保持不变。

## 现场测试报告

源码目录提供：

```cmd
New-AppIconChangerFieldTestReport.cmd
```

它会生成 Markdown 和 JSON 两份文件，默认保存到：

```text
Builds\FieldTests
```

报告会自动采集当前电脑名、Windows 版本、PowerShell / PowerShell 7 状态、管理员状态、待测包 SHA256、安装包 SHA256 和包内关键文件状态，并预置：

- 3 台设备验收矩阵。
- 6 类真实应用测试矩阵。
- 失败截图、诊断文本、问题包和回滚结果的证据栏。

这份报告是人工验收记录，不替代 `AppIconChanger-SelfTest.exe`，也不会修改系统或安装软件。

## 可选：安装包体验

如果需要查看安装后效果，可以在源码目录运行：

```cmd
Build-InstallerPackage.cmd
```

然后双击生成目录中的 `AppIconChangerSetup.exe`。默认安装到：

```text
%LOCALAPPDATA%\Programs\AppIconChanger
```

安装后检查：

- 桌面是否出现 `App Icon Changer` 快捷方式。
- 开始菜单是否出现 `App Icon Changer` 文件夹。
- Windows 设置的应用列表里是否出现 `App Icon Changer`。
- 主程序、安装器、卸载器和快捷方式是否显示 `Resources\ProductIcon.ico` 对应图标。
- 已安装目录中是否有 `AppIconChanger-Updater.exe` 和 `Uninstall-AppIconChanger.exe`。
- `AppIconChanger-SelfTest.exe` 是否通过。
- GUI 中 `更换本工具图标` 是否可用；测试后是否会关闭、更新、重启，并创建 `AppIconChanger_SelfIconBackups`。

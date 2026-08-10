# AppIconChanger 已知限制 / Known Limitations

本工具的目标是安全识别并尽量替换 Windows 应用图标，不承诺绕过系统保护、签名校验或应用自身更新机制。

## 支持边界矩阵

| 机制 | 支持状态 | 推荐方案 | 禁止或不建议动作 | 用户侧处理 |
| --- | --- | --- | --- | --- |
| 普通 `.lnk` | 稳定支持 | 修改 `IconLocation` 并刷新缓存 | 不直接改未知宿主 EXE | 桌面刷新；必要时重新固定 |
| 标准 EXE | 增强支持 | 替换 Windows group icon resource，先备份 | 不跳过备份；不承诺签名保持有效 | 关闭目标应用后执行 |
| Flutter | 增强支持 | 同步 `data\flutter_assets\assets\images\icon*` | 不批量替换业务图片 | 重启应用验证窗口 / 托盘图标 |
| Squirrel / Electron | 可支持但会被更新覆盖 | 定位 `app-*` 真实 EXE，同步根目录 `app.ico` | 不修改 `Update.exe` 当作最终应用 | 应用更新后可能需要重做 |
| Chrome / Edge PWA | 可支持但受浏览器重建影响 | 修改 Web Applications 图标源、`.ico.md5`、内部快捷方式 | 不修改 Chrome / Edge 浏览器宿主 EXE | 重新打开 PWA；必要时重新创建快捷方式 |
| WSL / system launcher | shortcut-only | 只改 `.lnk` 图标 | 不写回 `C:\Windows`、`wsl.exe`、`cmd.exe`、`powershell.exe` | 任务栏仍可能显示宿主图标 |
| MSIX / UWP / Store | 默认只诊断 | 实验项只尝试视觉资产并强确认 | 不接管 `WindowsApps` 权限，不绕过包签名 | 失败以诊断解释为准 |
| 任务栏固定项 | 不保证强制替换 | 解释 AppUserModelID、固定项缓存和窗口图标来源 | 不承诺突破 Windows 缓存 | 取消固定后重新固定，或注销 / 重启 Explorer |

## 不能保证替换的机制

- **任务栏固定项 / Taskbar pinned items**  
  Windows 任务栏可能读取固定记录、AppUserModelID、图标缓存或运行中进程的窗口图标。即使 EXE 和快捷方式已经替换，任务栏仍可能需要取消固定后重新固定、重启应用、重启 Explorer 或重新登录。

- **系统启动器 / System launchers**  
  `wsl.exe`、`cmd.exe`、`powershell.exe`、浏览器宿主等通常只是启动目标应用的宿主进程。默认只允许修改快捷方式，不直接修改 `C:\Windows` 下的系统 EXE。
  如果用户直接选择这些系统 EXE，工具只做诊断和明确拒绝；如果从原 `.lnk` 快捷方式回滚，旧版误放到 `C:\Windows\System32\AppIconChanger_Backups` 的事故备份会被迁移成 shortcut-only 备份，迁移时不会复制或写回旧目录里的系统 EXE。

- **Squirrel / Electron 自动更新应用**  
  Discord 等应用可能通过 `Update.exe --processStart xxx.exe` 启动，真实程序位于 `app-*` 目录。应用更新后可能覆盖已替换的 EXE 图标或 `app.ico`。`已管理应用` 可以在工具启动或用户手动扫描时识别 `app-*` 路径或哈希变化，并在确认后重应用；它不是常驻后台监控。

- **Chrome / Edge PWA**  
  PWA 图标可能来自浏览器的 Web Applications 目录、`.ico.md5`、内部快捷方式和浏览器缓存。工具会同步图标源并把成功方案登记为管理档案；浏览器重新生成资产后可检测并重应用，但浏览器宿主 EXE 始终不修改。

- **MSIX / UWP / Microsoft Store 应用**  
  这类应用受 `WindowsApps` 权限、包完整性、权限和签名机制影响。通过 `explorer.exe shell:AppsFolder\...` 启动的快捷方式会识别为 `msix-uwp`，默认只诊断并禁用写入；实验项需要强确认，不承诺稳定替换，也不接管目录所有权。

- **没有标准 group icon resource 的 EXE**  
  某些启动器或壳程序没有标准 Windows 图标资源，无法用普通 EXE 图标替换方式处理。建议改快捷方式或运行时资产。

- **应用内业务图片 / Business images**  
  工具只应替换命名明显的图标资产，例如 `app.ico`、`icon.ico`、`icon*.png`、`logo*.png`、`tray*.ico`。不应批量替换普通业务图片。

## 遇到失败时

优先使用“导出问题包”。问题包只记录路径、诊断摘要、日志和失败分类，不复制用户图片、EXE、快捷方式或应用私有数据。

开发回归时可在原生 GUI 点击“问题包→回归”，生成只包含分类元数据的 `case.json`。转换器会拒绝旧格式或缺少隐私标记的问题包；旧 PowerShell 回归脚本 `New-AppIconChangerRegressionCase.ps1` 和 `Test-AppIconChangerRegressionCases.ps1` 仅保留在开发源码中作为历史对照。

## 发布和分发边界

- 当前包未做正式代码签名，Windows Defender / SmartScreen 可能提示需要确认运行。
- 修改第三方 EXE 的任何资源都会破坏原发布者 Authenticode 签名。工具会识别、提示并备份签名原文件，但不能保留或重新生成发布者签名；回滚可恢复原始哈希和签名状态。
- EXE 包、安装包和受保护包是分发形态，不代表不能被逆向；受保护包只降低普通用户误改脚本的概率。
- 冻结包不会自动覆盖，发布前必须人工确认版本、README、验收报告和已知限制一致。
- 对不能稳定替换的应用，正确结果是清楚诊断、可回滚和可解释，不是强行修改系统保护目录。

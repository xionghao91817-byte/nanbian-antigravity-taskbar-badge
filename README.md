# Nanbian Antigravity Taskbar Badge

极简、完全静默的 **Windows 版 Antigravity 任务栏角标提醒插件**——零弹窗、零提示音、零 Electron / Node / Python 依赖，编译后总计仅约 **32 KB**。

> A tiny (~32 KB), silent, zero-dependency Windows taskbar overlay badge plugin for Google Antigravity.

---

## 核心特性

- **原图标原生贴标**：通过 Windows `ITaskbarList3::SetOverlayIcon` 直接把高 DPI 矢量角标贴在 Antigravity 任务栏图标右下角（不占托盘、不装桌宠）。
- **精准完工计数（`1`～`9`、`9+`）**：后台对话彻底完成后（`Stop` 且 `fullyIdle == true`），约 **0.1 秒**内角标 `+1`；**后台仍在渲染、下载或跑异步子任务时（`fullyIdle != true`）自动静默忽略，绝不误报**。
- **决策提醒（橙色 `!`）**：后台触发多选决策弹窗（`ask_question`）时，立即亮起橙底白字 `!` 并常亮，直到你切回窗口或完成选择；**对其他工具 0 额外 Hook 开销**。
- **切回自动清零 & 前台免打扰**：通过 Win32 `SetWinEventHook` 零轮询监听窗口焦点——只要切回 Antigravity 立即清零；Antigravity 本就在前台时不触发角标。
- **按需拉起、用完即走**：无需常驻开机自启；仅在 Hook 触发时无黑框分离拉起单实例守护进程，当所有 `Antigravity` 进程退出后约 6 秒自动安静退出。
- **极简安全边界**：100% 本地纯 C# 源码编译，零联网请求、零账号读取、零代理修改、不触碰全局 `hooks.json`。

---

## 环境要求

- Windows 10 / Windows 11 (x64)
- 已安装 Windows 版 **Antigravity**
- 无需安装 .NET SDK / Node.js / Python（直接调用 Windows 内置 `.NET Framework 4.x` 的 `csc.exe` 本地编译）

---

## 一键安装

在 Windows PowerShell 中运行：

```powershell
git clone https://github.com/xionghao91817-byte/nanbian-antigravity-taskbar-badge.git
cd nanbian-antigravity-taskbar-badge
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

安装脚本会自动：
1. 将插件安装至 `%USERPROFILE%\.gemini\config\plugins\taskbar-badge\`；
2. 用系统自带 `csc.exe` 编译 `bin\badge-daemon.exe`（~23 KB）与 `bin\badge-hook.exe`（~9 KB）；
3. 自检通过即可生效（如 Antigravity 插件页暂未刷新，重启一次 Antigravity 即可在 **Customizations → Plugins** 中一键开关）。

---

## 自定义配置

编辑 `%USERPROFILE%\.gemini\config\plugins\taskbar-badge\config.json`（支持热重载，保存即生效）：

```json
{
  "enabled": true,
  "logging": false,
  "badge_color": "#E53935",
  "attention_color": "#FF6D00",
  "text_color": "#FFFFFF",
  "border_color": "#FFFFFF",
  "ignore_termination_reasons": [
    "USER_CANCELED"
  ]
}
```

| 字段 | 说明 | 默认值 |
| :--- | :--- | :--- |
| `enabled` | 总开关（也可直接在 Antigravity 插件页关闭） | `true` |
| `logging` | 是否输出调试日志到同目录 `daemon.log` | `false` |
| `badge_color` | 完工数字角标背景色 | `#E53935` |
| `attention_color` | 决策惊叹号 `!` 背景色 | `#FF6D00` |
| `text_color` / `border_color` | 文字与外圈描边颜色 | `#FFFFFF` |
| `ignore_termination_reasons` | 忽略的 `Stop` 终止原因 | `["USER_CANCELED"]` |

---

## 一键卸载

```powershell
powershell -ExecutionPolicy Bypass -File "$env:USERPROFILE\.gemini\config\plugins\taskbar-badge\uninstall.ps1"
```

（支持 `-DryRun` 仅预览不改动。）

---

## English Summary

**Nanbian Antigravity Taskbar Badge** is a lightweight (~32 KB compiled) native Windows plugin for Google Antigravity:

- **Silent overlay badges** directly on the Antigravity taskbar icon via Win32 `ITaskbarList3::SetOverlayIcon` (no popups, no sound, no Electron).
- **Zero false positives during background tasks**: filters `Stop` events by `fullyIdle == true`, so ongoing background renders/commands won't trigger premature badges.
- **Orange `!` alert** on `ask_question` prompts (scoped strictly to `ask_question`, zero overhead on other tools).
- **Auto-clears on focus** via `SetWinEventHook` and **auto-exits** ~6s after Antigravity closes.
- **100% local & auditable**: compiles locally from ~500 lines of C# using Windows' built-in `csc.exe`.

```powershell
git clone https://github.com/xionghao91817-byte/nanbian-antigravity-taskbar-badge.git
cd nanbian-antigravity-taskbar-badge
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

## License

[MIT](LICENSE)

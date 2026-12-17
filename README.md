# desktop-use-mcp

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)

原生、零第三方依赖的 **Windows 桌面 Computer Use MCP Server**（基于 `.NET 8` + `PerMonitorV2` DPI 感知 + Win32 `SendInput` + Windows `UIAutomation`），通过标准 MCP Stdio（JSON-RPC 2.0）协议为 AI 客户端提供桌面视觉截屏、鼠键控制与窗口控件树读取能力。

## 特性

- **零外部依赖**：纯 .NET 8 Desktop Runtime 原生构建，无需 Python 环境或第三方驱动。
- **1:1 高 DPI 物理像素对齐**：启用 `PerMonitorV2`，彻底规避 125% / 150% 系统缩放导致的鼠标点击偏移问题。
- **视觉 + 控件树双轨定位**：`take_screenshot` 返回桌面图像（可选绘制当前鼠标准星）；`get_ui_elements` 通过 Windows UI Automation 返回按钮、输入框的精确中心坐标。
- **输入法无关文本注入**：`type_text` 使用 `KEYEVENTF_UNICODE` 直接发送 Unicode 字符（支持中文、英文、Emoji 与符号），不受当前输入法中英文状态干扰。
- **多屏幕虚拟桌面支持**：自动适配扩展屏及负坐标屏幕布局。

## 提供的工具（12 个）

| 类别 | 工具名 | 说明 |
| :--- | :--- | :--- |
| 屏幕与截图 | `get_screen_info` | 获取所有显示器分辨率、物理像素边界、虚拟桌面尺寸与当前指针坐标 |
| 屏幕与截图 | `take_screenshot` | 截取主屏、指定显示器、全部显示器或区域画面（支持 `jpeg`/`png` 与鼠标准星标记） |
| 鼠标控制 | `mouse_move` | 移动鼠标至指定物理屏幕像素坐标 `(x, y)` |
| 鼠标控制 | `mouse_click` | 在 `(x, y)` 执行左/右/中键单击、双击或三击 |
| 鼠标控制 | `mouse_drag` | 从起点平滑拖拽至终点 |
| 鼠标控制 | `mouse_scroll` | 垂直或水平滚轮滚动 |
| 键盘输入 | `type_text` | 通过 Unicode `SendInput` 输入任意文本 |
| 键盘输入 | `key_press` | 发送单键或组合热键（如 `ctrl+c`、`alt+tab`、`win+r`） |
| 窗口与 UIA | `list_windows` | 列出所有可见顶层窗口的 HWND、标题、进程名与边界坐标 |
| 窗口与 UIA | `focus_window` | 恢复最小化窗口并置前激活 |
| 窗口与 UIA | `get_ui_elements` | 遍历目标窗口 UI Automation 控件树并返回各元素中心点击坐标 |
| 节拍控制 | `wait_ms` | 暂停指定毫秒数（`10`–`30000` ms） |

## 环境要求与构建

- Windows 10 / Windows 11 (x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/)（运行仅需 .NET 8 Windows Desktop Runtime）

```powershell
git clone https://github.com/enginepa/desktop-use-mcp.git
cd desktop-use-mcp
dotnet build DesktopUseMcp.sln -c Release
dotnet test DesktopUseMcp.sln -c Release
```

构建产物位于 `src/DesktopUseMcp/bin/Release/net8.0-windows/`，也可直接发布为单目录便携版：

```powershell
dotnet publish src/DesktopUseMcp/DesktopUseMcp.csproj -c Release -o ./dist
```

## 在 MCP 客户端中配置（`mcp_config.json`）

将构建后的 `DesktopUseMcp.exe` 路径填入客户端配置：

```json
{
  "mcpServers": {
    "desktop-use": {
      "command": "<path-to-dist>\\DesktopUseMcp.exe",
      "args": []
    }
  }
}
```

## 安全与权限说明

- **UIPI 权限边界**：以普通用户权限启动时，仅可操作非管理员权限的桌面窗口；受 Windows UIPI 安全机制保护，普通进程无法向以管理员权限运行的窗口发送模拟点击或按键。
- **锁屏/安全桌面**：在系统锁屏或 UAC 安全桌面下，图形采集与输入注入会被操作系统拒绝。

## 作者与许可证

- **Authors**: Antigravity (Google DeepMind) & [enginepa](https://github.com/enginepa)
- **License**: [GNU General Public License v3.0](LICENSE)

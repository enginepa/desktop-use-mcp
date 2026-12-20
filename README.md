# desktop-use-mcp

> **状态说明（不再维护）**：本项目已停止功能迭代与日常维护（仓库保持开放、不归档）。全部 Text-First Windows 桌面感知与键鼠执行能力（L2–L4）已整体合并并演进至新一代原生 `.NET 11` 一体化引擎 **ComputerMcp**（集成 L1 CLI/文件/搜索/派单 + L2–L4 桌面控制 + 统一认证多路径网关）。

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)

原生、零第三方依赖的 **Windows 桌面 Computer Use MCP Server**（基于 `.NET 8` + `PerMonitorV2` DPI 感知 + Win32 `SendInput` + Windows `UIAutomation` + 本地 WinRT OCR），通过标准 MCP Stdio（JSON-RPC 2.0）协议为 AI 客户端提供 **Text-First 三层桌面感知与执行能力**。

## 特性

- **Text-First 默认纯文本感知**：`get_screen_snapshot` 将目标窗口的 UIAutomation 控件树与本机 WinRT OCR 融合为紧凑的纯文本坐标表（含短 ID、中心坐标与边界），默认不消耗图像 Token；`take_screenshot` 仅作为按需局部视觉兜底。
- **确定性元素执行**：基于快照短 ID（如 `1`、`O1`）的 `click_element` 与 `type_into_element`，执行前校验快照新鲜度、前台窗口与 UIPI 权限边界，支持可选自动置前重试。
- **并发隔离与防卡键保护**：只读工具可并发执行；所有变更/输入工具通过 `InputGuard` 单实例信号量串行门控，组合键、拖拽与多步输入序列在 `finally` 中自动补发键鼠抬起事件，进程退出与 stdin EOF 时同样兜底释放。
- **1:1 高 DPI 物理像素对齐**：启用 `PerMonitorV2`，彻底规避 125% / 150% 系统缩放导致的鼠标点击偏移问题。
- **输入法无关与远控兼容输入**：`type_text` / `type_into_element` 支持 `unicode`（默认，本地不受输入法影响）、`scancode`（硬件扫描码，透传远控与游戏窗口）与 `clipboard`（自动备份原剪贴板→粘贴→还原，用于远控输入中文）；`key_press` 支持硬件扫描码模式。
- **轻量多尺度图标匹配与点击防呆**：内置 `find_icon`（纯 C# 灰度多尺度 NCC，支持明暗主题自动反色，内置 Win11 开始/搜索/窗口控制图标并支持自定义模板图），`mouse_click` / `click_element` 支持 `verifyVisualChange` 像素帧差校验以防止点空。
- **多屏幕虚拟桌面支持**：自动适配扩展屏及负坐标屏幕布局。

## 提供的工具（16 个）

| 类别 | 工具名 | 说明 |
| :--- | :--- | :--- |
| 屏幕与感知 | `get_screen_info` | 获取所有显示器分辨率、物理像素边界、虚拟桌面尺寸与当前指针坐标 |
| 屏幕与感知 | `get_screen_snapshot` | **默认感知入口**：采集 UIA 控件树并按需融合 OCR，返回紧凑纯文本坐标表与 `snapshotId` |
| 屏幕与感知 | `take_screenshot` | 按需局部视觉兜底：截取主屏、指定显示器、全部显示器、指定窗口或 `region` 区域画面 |
| 屏幕与感知 | `find_icon` | 轻量多尺度灰度图标模板匹配（内置通用系统图标或自定义模板图，支持 ROI 与明暗反色） |
| 元素快捷执行 | `click_element` | 点击快照短 ID 元素中心点，支持 `left`/`right`/`middle`、`doubleClick`、`autoRefocus` 与 `verifyVisualChange` |
| 元素快捷执行 | `type_into_element` | 向快照短 ID 元素输入文本，支持 `mode`（`unicode`/`scancode`/`clipboard`）、`clearFirst`、`submit` 与 `autoRefocus` |
| 鼠标控制 | `mouse_move` | 移动鼠标至指定物理屏幕像素坐标 `(x, y)` |
| 鼠标控制 | `mouse_click` | 在 `(x, y)` 执行左/右/中键单击、双击或三击，支持可选 `verifyVisualChange` 画面变化校验 |
| 鼠标控制 | `mouse_drag` | 从起点平滑拖拽至终点 |
| 鼠标控制 | `mouse_scroll` | 垂直或水平滚轮滚动 |
| 键盘输入 | `type_text` | 输入文本，支持 `unicode`（默认）、`scancode`（远控/游戏英文）与 `clipboard`（远控中文粘贴） |
| 键盘输入 | `key_press` | 发送单键或组合热键（如 `ctrl+c`、`alt+tab`、`win+r`），支持可选 `useScancode` 硬件扫描码 |
| 窗口与 UIA | `list_windows` | 列出所有可见顶层窗口的 HWND、标题、进程名与边界坐标 |
| 窗口与 UIA | `focus_window` | 恢复最小化窗口并置前激活 |
| 窗口与 UIA | `get_ui_elements` | 遍历目标窗口 UI Automation 控件树并返回各元素中心点击坐标 |
| 节拍控制 | `wait_ms` | 暂停指定毫秒数（`10`–`30000` ms） |

### 关键参数说明

- **`get_screen_snapshot`**：`windowHandle`（十进制或 `0x` 十六进制，省略取当前前台窗口）、`windowTitle`、`maxElements`（默认 `300`，`1`–`2000`）、`maxDepth`（默认 `15`，`1`–`25`）、`timeoutMs`（默认 `2500`，`200`–`10000`）、`ocrMode`（`auto` / `force` / `off`，默认 `auto`；`auto` 下除 `minUiaNodes` 阈值外还支持主内容区 UIA 空洞检测 `void_fallback` 自动回退 OCR）、`minUiaNodes`（默认 `8`）、`region`（可选 `{x, y, width, height}` 区域裁剪 OCR，小区域自动 2x 放大预处理）、`diffFromLast`（默认 `false`，输出 `ADDED`/`REMOVED`/`CHANGED` 增量差异）。
- **`take_screenshot`**：L3 区域优先视觉兜底，旧参数完全兼容；新增 `aroundElementId`（按当前快照短 ID + `padding` 自动裁剪 1:1 局部高清图）、`snapshotId`、`padding`（默认 `80`，`0`–`600`）、`region`（`{x, y, width, height}` 物理像素裁剪）、`windowHandle`（仅截取指定窗口区域）；未显式指定 `maxWidth` 时按模式智能默认（局部裁剪 `0` 保持 1:1 原生像素、窗口 `1280`、全屏概览 `960`）；`format` 为 `jpeg` / `png`（默认 `jpeg`）；`quality` 默认 `75`（`30`–`100`）。
- **审计日志（可选）**：设置环境变量 `DESKTOP_USE_AUDIT_LOG=<path.jsonl>` 后，自动以无 BOM UTF-8 JSONL 记录每次工具调用的层级（`L1_UIA`/`L2_UIA_OCR`/`L2_5_ICON`/`L3_VISION`）、`ocrTrigger`、`captureMode`、耗时与错误码。
- **`click_element` / `type_into_element`**：`elementId`（必填，如 `"1"` 或 `"O1"`）、`snapshotId`（可选，不匹配返回 `ERR_STALE_SNAPSHOT`）、`autoRefocus`（默认 `false`，前台窗口变化时尝试置前一次并复核）；`click_element` 另支持 `button` 与 `doubleClick`，`type_into_element` 另支持 `text`、`clearFirst`、`submit`。

## 环境要求与构建

- Windows 10 2004 (19041) / Windows 11 (x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/)（运行仅需 .NET 8 Windows Desktop Runtime）

```powershell
git clone https://github.com/enginepa/desktop-use-mcp.git
cd desktop-use-mcp
dotnet build DesktopUseMcp.sln -c Release
dotnet test DesktopUseMcp.sln -c Release
```

构建产物位于 `src/DesktopUseMcp/bin/Release/net8.0-windows10.0.19041.0/`，也可直接发布为单目录便携版：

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

## 安全、权限与结构化错误码

- **UIPI 权限边界**：以普通用户权限启动时，仅可操作非管理员权限的桌面窗口；访问高权限窗口会返回 `ERR_ELEVATED_WINDOW`（附带 `hwnd` 与 `processName`）。
- **锁屏/安全桌面**：在系统锁屏或 UAC 安全桌面下，图形采集与输入注入会被操作系统拒绝，立即返回 `ERR_DESKTOP_UNAVAILABLE`。
- **快照状态机**：快照 ID 过期返回 `ERR_STALE_SNAPSHOT`，元素不存在返回 `ERR_ELEMENT_NOT_FOUND`，执行前前台窗口变化且未成功置前返回 `ERR_FOCUS_CHANGED`；均应重新调用 `get_screen_snapshot`。
- **OCR 降级**：系统缺失 OCR 语言包时自动降级为纯 UIA 输出，并在快照头标注 `ocrStatus=unavailable_no_language_pack`。

## 作者与许可证

- **Authors**: Antigravity (Google DeepMind) & [enginepa](https://github.com/enginepa)
- **License**: [GNU General Public License v3.0](LICENSE)

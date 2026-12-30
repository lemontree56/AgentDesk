# 智境桌面（AgentDesk）

将 Windows 原生 **Child Session（子会话）** 虚拟桌面封装为轻量、零依赖、高 DPI 清晰的独立桌面软件。

专为 **AI Agent 自动化操作桌面/浏览器** 与 **多工作区隔离** 场景打造：让你在主桌面正常办公的同时，AI 可以在独立子会话虚拟桌面中操控鼠标键盘、操作隔离浏览器与桌面应用，**互不抢键鼠焦点、互不污染剪贴板与浏览器登录态**。

> 纯 C# + Windows 内置 .NET Framework 4.x 编译（无需安装 Visual Studio 或 .NET SDK，绿色便携、总编译体积不足 250 KB）。

---

## 核心特性

### 1. 后台系统托盘 & 全局快捷键
- **状态感知托盘图标**：多分辨率自定义图标，托盘角标实时显示连接状态（绿=已连接 / 黄=连接中 / 红=已断开）。
- **一键呼出 / 收起**：左键单击托盘图标或按下全局快捷键 **`Ctrl + Alt + V`**，即时切换显示/隐藏；点击窗口关闭按钮可收回后台托盘，子会话内所有程序持续运行。
- **单实例唤醒 & 断连自恢复**：重复启动自动唤醒已有窗口；托盘进程异常重启时可无感接管后台既有宿主；休眠唤醒后自动重连；系统注销/关机时优雅释放子会话。
- **防子会话套娃**：内置 `WTSGetActiveConsoleSessionId` 检测，即使开启开机自启，子会话内也会自动拦截嵌套拉起。

### 2. 分辨率、DPI 缩放与全屏体验
- **窗口顶部栏 + 托盘双入口**：一键切换 9 档常用预设（`1280×720` 至 `3840×2160`），或通过自定义对话框配置任意偶数分辨率与虚拟桌面 DPI（100%–200%）。
- **动态分辨率**：支持「匹配当前窗口大小」及「拖拽/最大化窗口时自动调整分辨率」，画面无拉伸发虚。
- **Per-Monitor V2 高 DPI 感知**：高分屏（125%/150%/200%）下文字与画面清晰锐利。
- **无边框全屏 & 自适应悬浮条**：全屏时顶部控制条自动隐藏，鼠标移至屏幕上边缘滑出（DPI 自适应排版，支持固定/退出全屏/切分辨率/收回托盘）。

### 3. 剪贴板隔离 & 免剪贴板键鼠注入
- **一键隔离剪贴板**：支持在顶部工具栏或托盘菜单随时开关「禁用剪贴板共享」，无缝重连生效且**不关闭子会话内任何运行中程序**。
- **免剪贴板、防输入法拦截的命令注入**：通过 `IMsRdpInputSink` 注入并自动封装 UTF-8 临时脚本，即使隔离剪贴板、处于中文输入法状态或路径包含中文/长 URL 也能稳定在子会话内拉起应用。

### 4. 会话感知智能浏览器分流（`VDBrowser.exe`）
- **独立用户目录隔离**：支持自动检测 `ego (lite)`、Google Chrome、Microsoft Edge、Brave、Firefox，并为子会话浏览器分配独立配置目录（`data/browser-profiles/<browser>`），不与主桌面浏览器抢锁或串登录态。
- **默认浏览器自动分流**：可将「智境智能浏览器」设为 Windows 默认浏览器：
  - **主桌面**点击链接 → 自动转发给你的主桌面默认浏览器；
  - **智境桌面内**点击链接 → 自动在子会话内用独立隔离浏览器打开，彻底解决虚拟桌面应用打开链接串回主桌面的问题。

### 5. 会话级自启动分发器（`SessionStartup.exe`）
- 解决 Windows Child Session 与主桌面共享当前用户 `HKCU\Run` 导致自启动软件混乱的问题。
- 通过 `data/session-startup.json`（参见 [examples/session-startup.example.json](examples/session-startup.example.json)）精确控制：
  - `mainDesktopOnly`：仅在主桌面启动的应用；
  - `virtualDesktopOnly`：仅在智境桌面子会话启动的应用（支持独立 `--user-data-dir` 与自定义环境变量）；
  - `virtualDesktopSuppressProcesses`：仅在子会话内抑制的 UWP/后台常驻自启进程（绝不影响主桌面）；
  - 同时支持 `--main-only <exe>` / `--vd-only <exe>` 包装模式接入 Windows 计划任务。

### 6. 代理面板快捷联动（可选）
- 若本机运行 Clash Verge（Mihomo 内核）并开启了本地 `external-controller`，可从工具栏/托盘一键在智境桌面独立浏览器内打开 MetaCubeXD 控制面板，便于 AI 或用户在隔离环境中查看和切换节点（密钥动态从本机配置读取，不写入任何代码或日志）。

---

## 系统要求

- Windows 10 / Windows 11（专业版 / 企业版 / 教育版等支持 Windows Child Sessions / RDP 的版本）
- Windows 自带 .NET Framework 4.x（无需额外安装运行库）

---

## 从源码构建

项目使用 Windows 内置的 `.NET Framework 4.0 csc.exe` 编译，零外部依赖，兼容 PowerShell 5.1 与 PowerShell 7：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

构建完成后会在当前目录生成多分辨率图标 `app.ico` 与以下 4 个可执行文件：

| 文件 | 说明 |
| :--- | :--- |
| `DSHVirtualDesktop.exe` | 主程序（系统托盘、全局快捷键、单实例 IPC、配置管理） |
| `ChildDesktopHost.exe` | RDP Child Session 宿主、顶部控制栏、全屏悬浮条与本地 HTTP API |
| `VDBrowser.exe` | 独立浏览器启动器 & 主/虚拟桌面会话感知默认浏览器路由器 |
| `SessionStartup.exe` | 主桌面与虚拟桌面分离自启动调度器 |

---

## 常用命令行参数

### `DSHVirtualDesktop.exe`
- `--tray`：静默启动并直接驻留后台系统托盘。
- `--open-dsh`：启动后自动在虚拟桌面中打开 DeepSeek Harness。

### `VDBrowser.exe`
- `--register` / `--unregister`：向当前用户注册/注销「智境智能浏览器」以便在 Windows 默认应用中选择。
- `--route [URL]`：按当前进程所在会话自动路由到主桌面浏览器或虚拟桌面独立浏览器。
- `[URL]`：直接以隔离配置目录启动虚拟桌面独立浏览器。

### `SessionStartup.exe`
- 无参数：读取 `data/session-startup.json` 并按当前会话分发启动项。
- `--main-only <exe> [args...]`：仅在主桌面会话执行目标程序。
- `--vd-only <exe> [args...]`：仅在子会话执行目标程序。

---

## 目录结构

```text
AgentDesk/
├── src/
│   ├── DSHVirtualDesktop.cs    # 托盘主程序与配置/热键/IPC 管理
│   ├── ChildDesktopHost.cs     # Child Session RDP ActiveX 宿主与控制 UI
│   ├── VDBrowser.cs            # 独立浏览器与默认浏览器会话分流
│   └── SessionStartup.cs       # 会话级开机自启动分发器
├── examples/
│   └── session-startup.example.json
├── app.manifest                # Per-Monitor V2 高 DPI 与视觉样式清单
├── icon.svg                    # 矢量源图标
├── app.ico                     # 多分辨率应用图标（可由 build.ps1 重新生成）
├── build.ps1                   # 零依赖一键编译脚本
├── LICENSE                     # MIT License
└── README.md
```

运行时的用户配置、日志与独立浏览器配置均保存在程序同级 `data/` 目录下（纯绿色便携，已由 `.gitignore` 排除）。

---

## 常见问题

**Q：智境桌面是虚拟机吗？性能开销大吗？**  
不是传统虚拟机，它基于 Windows 原生多会话（Child Session + 本地 RDP 环回）机制，共享同一套系统内核与文件系统，无需分配固定内存或虚拟磁盘，启动快、资源占用极低。

**Q：AI 在智境桌面里操作鼠标键盘，会和主桌面抢焦点吗？**  
不会。Windows 为每个会话维护独立的桌面输入队列，智境桌面收到后台输入或内部 UI 自动化操作时，不会抢占你在主桌面的鼠标指针与键盘焦点；开启「禁用剪贴板共享」后剪贴板也完全隔离。

---

## License

本项目基于 [MIT License](LICENSE) 开源。

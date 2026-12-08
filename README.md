# MonitorHUD

桌面硬件监控悬浮条 + 主面板，类 Game++ 风格。屏幕顶部一根半透明悬浮条实时显示硬件状态，点开主面板可看数值卡片、曲线图和详细设置。

![MonitorHUD 主面板截图：顶部一排数值卡片显示 CPU 占用、CPU 温度、主板温度、GPU 占用、GPU 温度、下载与上传速度、内存和显存进度条；中间是 CPU / 内存 / GPU 三条实时曲线；底部是悬浮条显示内容的勾选列表与刷新间隔、字号、透明度、样式等设置项](screenshot-main.png)

## 功能

- **悬浮条**：CPU 占用 / CPU 温度 / 主板温度 / 内存占用 / GPU 占用 / 显存占用 / GPU 温度 / GPU 功耗 / 网速（下载↑上传↓）/ 游戏帧率（FPS），末尾固定显示秒级系统时间（与任务栏一致）。
- **两种样式**：文字（一行紧凑）/ 卡片（带进度条），字号、透明度可调。
- **固定所有虚拟桌面**：用 `Win+Tab` 切到桌面二、三，悬浮条依然可见；主面板只留在启动它的桌面。
- **单实例**：重复双击 exe 不会开第二个进程、第二根悬浮条，只会把已运行的主面板唤出来。
- **托盘**：关闭窗口最小化到托盘；双击托盘图标或右键菜单「打开主面板」唤出；右键菜单另有「重新启动」（先拉起新进程再关掉自己，配置、悬浮条位置全部保留）和「以管理员身份重新启动」（弹 UAC 提权后重启，用于读取 CPU / 主板温度）。
- **开机自启**：主面板勾选「开机自动启动」即写入当前用户启动项（`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`），不需要管理员权限；勾选状态直接读注册表，被外部工具清理过也能如实显示。
- **自定义**：勾选决定悬浮条显示哪些项，上移/下移调整顺序，位置自动记忆，拖到屏幕顶部自动磁力吸附。
- **鼠标穿透**：锁定后悬浮条不挡游戏/鼠标操作。
- **配置持久化**：所有设置写入 `%APPDATA%\MonitorHUD\config.json`，重启保留。

## 下载与运行

任选一种方式取：

- **Releases（推荐）**：到 [Releases](https://github.com/jyp74664-ops/MonitorHUD/releases) 下载最新版的两个文件——`MonitorHUD.exe` 和 `PresentMon.exe`，**必须放在同一目录**，附中文更新说明。
- **仓库内**：点开 [`dist/MonitorHUD.exe`](dist/MonitorHUD.exe) 和 [`dist/PresentMon.exe`](dist/PresentMon.exe)，分别点右上角「Download raw file」后放进同一个文件夹。这份同样与当前源码同步。

程序为单文件发布，双击即可运行，但**需要本机已安装 .NET 10 桌面运行时**（.NET Desktop Runtime）。未安装时系统会提示缺少运行时，不会静默失败。

- **显示 CPU / 主板温度、游戏帧率需要以管理员身份运行**：程序跑起来后，右键托盘图标 → 「以管理员身份重新启动」，在 UAC 弹窗点「是」即可，不用重新找 exe。温度来自 WMI 热区（`MSAcpi_ThermalZoneTemperature`），帧率来自 PresentMon 的 ETW 会话（`failed to start trace session: access denied` 就是权限不足），非管理员权限都读不到；UAC 点「否」则维持当前实例继续运行，不会把程序关掉。
- GPU 占用 / 显存 / GPU 温度 / GPU 功耗来自 `nvidia-smi`，需要 NVIDIA 驱动；无 NVIDIA 显卡时这几项留空，其余功能正常。功耗为实时值（W），取不到时显示 `--` 而不是 0；部分驱动不暴露 `power.draw` 或返回 `[N/A]`，属正常现象，不影响其他指标。
- 游戏帧率需要随包的 `PresentMon.exe` 与 `MonitorHUD.exe` 放在同一目录；单独拷贝 exe 会显示「找不到 PresentMon.exe」。
- 首次运行悬浮条在屏幕顶端，位置可用鼠标拖动（未锁定时）。

## 操作

**悬浮条**
- 未锁定时左键按住可拖动，靠近屏幕顶边自动吸附。
- 右键菜单：打开主面板 / 锁定（鼠标穿透）/ 退出。

**主面板**
- 左侧勾选列表：点文字行只选中（用于调顺序），点方框或按空格切换是否显示。
- 「▲上移」「▼下移」：调整选中项在悬浮条上的显示顺序。
- 右侧：刷新间隔（500–5000ms）、悬浮条字号（8–20）、透明度（0.30–1.00）、样式。
- 关闭窗口：按设置最小化到托盘或真正退出。

## 游戏帧率（FPS）的口径与权限

- **数据源**：随包分发的官方 PresentMon（GitHub 仓库 `GameTechDev/PresentMon`）v2.6.0 控制台程序（`PresentMon.exe`，SHA256 `b2a706bc…f1af`，可从官方 Releases 校验）。它读取显卡 Present 事件的 ETW 轨迹，不是桌面合成帧率、不是 GPU 占用推算、也不是动画帧率。
- **口径**：显示为最近 60 个 `MsBetweenPresents` 间隔的平均值换算出的 FPS，即**应用真正提交呈现的帧率**。开启 DLSS/FSR 帧生成时，统计的是插帧后的上屏帧，数值会高于游戏内显示的「原生 FPS」——这不是误差，是两者口径不同。它既不等于显示器刷新率（`Hz`），也不等于 Windows 桌面帧率。
- **权限**：PresentMon 需要管理员权限，或把当前用户加入 `Performance Log Users` 组并重新登录。普通权限下程序显示 `-- FPS`，主面板给出「以管理员身份重新启动」提示；重启入口沿用托盘菜单，不会额外弹 UAC 打断游戏。
- **目标进程（全局 Present 识别）**：PresentMon 不加 `--process_id` / `--process_name` 过滤，而是采集系统里所有进程的 Present 事件；CSV 每行自带 `Application` / `ProcessID`，因此不需要靠「像不像游戏」去猜——**真正提交画面的进程就是目标**。自动模式下，前台进程只要也在出帧就优先它；否则取 FPS 最高的进程，并做 80% 滞回避免目标抖动。系统外壳进程（explorer / DWM / 主面板自身等）已排除，浏览器保留，网页游戏也能跟踪。
- **下拉框**：主面板右侧「帧率目标进程」第 0 项为「自动 · 出帧进程优先」，后面最多 10 项：`● 进程名 · FPS · PID` 是当前正在出帧的进程（排最前），其余用有窗口或内存超过 800 MB 的进程按工作集降序补齐，格式 `进程名 · 内存 · PID`。列表每 4 秒自动重扫，旁边的 `⟳` 图标可手动立即重扫；重扫不打断已展开的下拉框，也不重置手动选中的进程（该进程退出后才退回自动）。手动选择按 PID 钉死，目标不出帧时显示 `--`，不会偷偷切到别的进程。
- **无数据时**：显示 `--` 而不是 `0`，避免把「采不到」误读成「0 帧」。目标进程退出、画面静止超过 1.5 秒、或游戏不走 D3D/DXGI 呈现路径时都会回到 `--`。

## 从源码构建

需要 .NET 10 SDK（Windows）：

```bash
dotnet build MonitorHUD.csproj -c Release
dotnet publish MonitorHUD.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

产物为 `publish\MonitorHUD.exe`（单文件，需本机已装 .NET 10 运行时），`PresentMon.exe` 会被自动复制到同一目录；分发时两个文件必须放在一起。

## 实现说明

- C# / WinForms（.NET 10），单文件发布。
- CPU / 内存：原生 P/Invoke；网速：网卡累计字节数差值；GPU：`nvidia-smi` 子进程；温度：WMI 热区（启发式：温度最高的热区当 CPU，第二高当主板）。
- 虚拟桌面固定走 `IVirtualDesktopPinnedApps.PinView`，守护用 `DWMWA_CLOAKED` 判断窗口是否真被系统隐藏；悬浮条是独立顶层窗口（非主面板附属窗口），否则切桌面时会被连带隐藏。
- 程序图标为项目内 `app.ico`，同时嵌入程序集供单文件发布时托盘/窗口使用。
- 「重新启动」不是简单地 terminate + start：新进程带 `--restart-after <旧PID>` 参数启动，在抢单实例 Mutex 之前先等旧进程彻底退出。否则新进程会把自己判成"重复实例"，唤醒旧进程后自己退出，外部观察就是程序被关掉了。「以管理员身份重新启动」走同一套机制，只是启动信息多一个 `runas` 谓词——管理员与普通权限共用同名 Mutex，不等待一样会撞车。
- 提权被拒绝时抛 `Win32Exception`（`ERROR_CANCELLED` = 1223），此时只提示、不退出当前实例；否则就成了"点了没反应还把自己关了"。
- 开机自启只写 `HKCU`，不改 HKLM、不装服务、不需要提权。判断是否已开启时会校验注册表路径与当前 exe 路径是否一致，程序被挪过位置就视为未开启。

## 已知限制

- **管理员模式下程序占用自身 exe，普通权限无法覆盖更新**：需要先在托盘「退出」，再替换文件。开机自启项以普通权限运行，所以开机后仍读不到温度——要开机即以管理员运行，得改用任务计划程序（`schtasks /create /rl highest`），本程序未内置。
- 主板温度依赖主板暴露的 ACPI 热区；本机只有一个热区时，「主板温度」可能与 CPU 温度相同或读不到。这不是程序 bug。
- 温度读取为启发式，不保证所有主板型号都准确。
- 无 NVIDIA 显卡时 GPU 相关项不显示数据。
- **没有 CPU 功耗项**：Windows 不提供系统级的 CPU 功耗 API，本机也未安装 Intel Power Gadget / HWiNFO / LibreHardwareMonitor / OpenHardwareMonitor 等任何可读取功耗的数据源。读取酷睿 i9-13900HX 的封装功耗（Package Power）需要访问 MSR 寄存器，必须引入带内核驱动的第三方库（如 LibreHardwareMonitor 的 WinRing0）并以管理员身份运行。为保持零额外依赖，本版本只提供 GPU 功耗；若后续引入上述库并实测可读，再补这一项。
- 游戏帧率依赖游戏通过 D3D / DXGI 的 Present 提交画面；纯 GDI 绘制、部分反作弊或沙箱环境可能采不到。管理员权限或 `Performance Log Users` 组是硬性要求，普通权限下该项恒为 `--`。

## 帧率采集实现要点

- `FpsProbe` 按需启动 PresentMon 控制台程序（全局采集），解析 stdout CSV 的 `Application` / `ProcessID` / `MsBetweenPresents` 列，按 PID 分别维护最近 60 帧；未勾选帧率项时完全不启动外部进程。
- stdout 与 stderr 双路持续读取：只重定向不读取会让子进程写满 stderr 管道后死锁（与 `MonitorService.RunAndCapture` 踩过的坑同源）。
- 采集进程全程只启一个，切换目标不再重启；`ForegroundTarget.Excluded` 是外壳进程名单的唯一来源，`ProcessScanner` 与出帧识别共用。手动 PID 优先于进程名，主面板自身永远排除。
- PresentMon 的 ETW 会话与普通权限互斥，权限判断来自 stderr 的 `access denied`，失败后进入 10 秒冷却，避免每秒启停进程。

## 版本记录

- **v1.2.1（2026-12-04）**：悬浮条与主面板新增 GPU 实时功耗（W），数据源为 `nvidia-smi power.draw`，与现有 GPU 指标共用一次查询、无额外依赖；取不到显示 `--`。CPU 功耗因本机无现成数据源暂未提供，原因见「已知限制」。
- **v1.2.0（2026-11-30）**：新增游戏帧率（FPS），数据源为官方 PresentMon v2.6.0。采用全局 Present 识别——不指定目标进程，靠 CSV 的 `Application` / `ProcessID` 找出真正提交画面的进程；自动模式优先前台出帧进程，否则取 FPS 最高并做 80% 滞回防抖。主面板新增「帧率目标进程」下拉框（`⟳` 手动重扫、4 秒自动刷新、出帧进程带 `●` 与实时 FPS），系统外壳进程统一排除。随包新增 `PresentMon.exe`，必须与主程序同目录。
- **v1.1.0（2026-11-25）**：托盘重启、开机自启与稳定性修复。

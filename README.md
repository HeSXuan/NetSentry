# 网络哨兵 NetSentry 1.3

一个面向 Windows 的 **VPN / 代理环境监测工具**。它只读取本机可见的网络状态，帮助你确认系统代理、VPN 隧道、代理程序、监听端口和公网出口特征，并提供 Ping 与局域网扫描工具。

> **只读原则**：不修改代理、DNS、路由或 VPN 设置，不结束进程，不拦截连接，不安装驱动，不需要管理员权限。

![网络哨兵总览](docs/preview-dashboard.png)

## 1.3 更新

- **Ping 与局域网扫描拆分为独立页面**：左侧导航分别是“Ping 测试”和“局域网扫描”，不再挤在同一个“网络工具”页面。
- **首页可视化升级**：新增连接状态环形图（已建立 / 监听中 / 其他）、活跃应用 TOP 5 横向条形图、连接总数和实时流量峰值，保留代理暴露指数与流量趋势。
- Ping 页面可以独立使用完整参数，局域网扫描页面拥有更大的结果列表空间。

## 1.2 更新

- **Ping 参数完整支持**：
  - `-t` 持续 Ping，直到手动点击“停止”；
  - `-n <次数>` 指定发送次数（1–1000）；
  - `-l <字节>` 指定每个 ICMP 数据包大小（1–65500）；
  - `-a` 反向解析 IP 对应的主机名；
  - `-i <TTL>` 设置发送数据包的 TTL（1–255）。
- 参数直接在“Ping 测试”页面设置，当前参数会实时显示；持续 Ping 时自动禁用次数输入。

## 1.1 更新

- **独立后台监测引擎**：监测循环运行在专用后台线程，不再依赖窗口计时器；隐藏到托盘、最小化或窗口无响应时仍会持续扫描。
- **后台守护**：可在设置中启用计划任务，登录 Windows 时自动以托盘方式启动，并在异常退出后自动重启。
- **关闭窗口默认保持后台监测**：关闭按钮隐藏到托盘，监测不中断；可从托盘菜单彻底退出。
- **Ping 工具**：实时回复列表、丢包、最小/最大/平均延迟。
- **局域网扫描**：选择私有网段后并发探测最多 254 个地址，结合 ICMP 与 ARP 缓存显示在线设备、网关、本机、MAC 与延迟。
- **可观测的运行状态**：设置页显示后台引擎、上次扫描耗时、累计扫描次数与失败次数。

## 功能

- **总览仪表盘**：代理暴露指数、VPN 隧道、代理程序、系统代理、活动连接和实时流量。
- **连接监视**：读取 Windows TCP 表，显示本地/远端地址、连接状态、所有者 PID 与进程，标记代理程序和常见代理端口。
- **代理与 VPN**：检查 WinINET 系统代理、PAC、WinHTTP 代理、代理环境变量、VPN/隧道网卡、代理进程与代理监听端口。
- **网络详情**：网卡、IPv4 路由、默认路由是否经过 VPN、DNS、网络出口 IP、WARP 状态和 ASN。
- **Ping 测试**：独立页面，支持次数、包大小、主机名、TTL 与持续 Ping。
- **局域网扫描**：独立页面，ICMP + ARP 发现当前私有网段设备。
- **公网出口检测（可选）**：查询公网 IP 的归属、WARP / 代理 / 数据中心标记；默认不自动执行。
- **监测日志**：记录状态变化和特征出现/消失，支持按级别筛选、导出 CSV、清空本机日志。
- **导出**：连接列表 CSV、诊断报告 TXT、日志 CSV。
- **托盘运行**：关闭窗口后保持后台监测，可从托盘恢复或退出。
- **自动保存设置**：刷新频率、启动监测、后台守护、托盘、通知、出口检测间隔等。

![网络详情](docs/preview-network.png)

## 快速开始

### 直接运行已编译版本

从 [GitHub Releases](https://github.com/HeSXuan/NetSentry/releases/latest) 下载 `NetSentry-v1.3.0-win64.zip`，解压后进入程序目录：

1. 双击 `NetSentry.exe`，或双击 `启动网络哨兵.cmd`。
2. Windows 10/11 x64。
3. 需要 **.NET 8 Desktop Runtime**。如果电脑尚未安装，程序会提示缺少运行时；可从微软官网安装 “.NET 8 Desktop Runtime x64”。

> 程序未做商业代码签名，Windows SmartScreen 可能提示“未知发布者”。确认文件来自本发布包后，可选择“更多信息 → 仍要运行”。

程序不需要管理员权限。首次启动会询问是否启用“后台守护”，之后可在设置中随时开关。

### 从源码构建

要求：Windows 10/11、.NET 8 SDK 或更高版本 SDK。

```powershell
cd NetSentry
dotnet build src\NetSentry\NetSentry.csproj -c Release -p:NuGetAudit=false
```

如果网络无法访问 NuGet，使用 `-p:NuGetAudit=false -p:RestoreIgnoreFailedSources=true`。项目没有第三方 NuGet 依赖，使用系统自带的 WPF / WinForms。

构建输出：

```text
src/NetSentry/bin/Release/net8.0-windows/win-x64/NetSentry.exe
```

运行只读诊断探针（无需图形界面）：

```powershell
dotnet run --project tools\NetSentry.Probe\NetSentry.Probe.csproj
```

## 后台持续监测

旧版本在窗口线程里使用 `DispatcherTimer`，窗口隐藏、最小化或 UI 忙碌时可能延迟扫描，程序被结束后也无法恢复。1.1 做了两层修复：

1. **独立监测线程**：`BackgroundMonitoringService` 使用专用后台线程扫描，与 WPF Dispatcher 解耦。隐藏窗口不会停表，扫描周期和状态可在设置页查看。
2. **可选计划任务守护**：启用后创建名为 `NetSentry Background Monitor` 的**当前用户**计划任务：
   - 登录后延迟 5 秒执行 `NetSentry.exe --background`，直接隐藏到托盘；
   - 异常退出后最多重启 3 次（间隔 1 分钟）；
   - 使用 `InteractiveToken` / `LeastPrivilege`，不请求管理员权限；
   - 在设置中关闭“后台守护”会删除该计划任务。

计划任务不会上传数据，也不修改网络配置。它只负责保证监测进程的持续运行。

## 网络工具页面

### Ping 测试

![Ping 测试](docs/preview-ping.png)

输入域名或 IPv4 地址，支持与 Windows `ping` 对应的参数：

| 参数 | 功能 |
| --- | --- |
| `-n <次数>` | 指定发送的数据包数量，1–1000，默认 4 |
| `-l <字节>` | 指定每个 ICMP 数据包大小，1–65500，默认 32 |
| `-a` | 对目标 IP 做反向解析，显示主机名 |
| `-i <TTL>` | 设置发送数据包的 TTL，1–255，默认 128 |
| `-t` | 持续 Ping，直到点击“停止” |

界面会显示：

- 每次请求的地址/主机名、延迟、TTL 与状态；
- 发送/收到数量、丢包率、最小/最大/平均延迟；
- 持续 Ping 时实时累计发送/接收数量，停止后保留完整汇总。

Ping 结果不参与代理暴露评分，也不会保存目标域名以外的信息。

### 局域网扫描

![局域网扫描](docs/preview-lan.png)

自动列出本机私有 IPv4 网段（10/8、172.16/12、192.168/16），并且：

- 每个网段最多扫描 254 个地址，避免误扫大网段；
- 并发发送 ICMP 请求，同时读取本机 ARP 缓存；
- 显示在线/网关/本机/ARP 可见、MAC 地址和延迟；
- 只扫描当前私有网段，不访问公网，不修改目标设备；
- 可随时点击“停止”取消扫描。

设备可能关闭 ICMP 或启用防火墙，因此“ARP 可见”不代表设备完全在线；扫描结果仅用于本机网络排查。

## 界面

| 代理与 VPN | 设置 |
| --- | --- |
| ![代理与 VPN](docs/preview-proxy-vpn.png) | ![设置](docs/preview-settings.png) |

## 检测逻辑

| 检查项 | 说明 |
| --- | --- |
| 系统代理 | 读取 HKCU WinINET `ProxyEnable` / `ProxyServer` / `ProxyOverride`、PAC `AutoConfigURL`、自动检测标志 |
| WinHTTP | 只读执行 `netsh winhttp show proxy` 并解析结果 |
| 环境变量 | `HTTP_PROXY`、`HTTPS_PROXY`、`ALL_PROXY`、`SOCKS_PROXY` 等 |
| VPN / 隧道网卡 | 按网卡类型（PPP / Tunnel）以及 TAP、TUN、WireGuard、OpenVPN、Tailscale、ZeroTier 等关键字识别 |
| 默认路由 | 解析 IPv4 路由表，判断默认流量或 `/1 + /1` 策略路由是否经过 VPN |
| 代理进程 | 匹配常见代理、VPN、企业接入、调试代理和游戏加速器的进程名 |
| 代理端口 | 检查 1080、7890、7891、10808、10809、9050 等常见本地代理端口的监听状态 |
| TCP 连接 | 使用 Windows TCP 表读取连接，按 PID 关联进程 |
| DNS | 读取活动网卡的 DNS；标记 VPN 网卡上的 DNS |
| 公网出口 | 可选查询公网 IP、归属、WARP、代理/数据中心标记 |

### 代理暴露指数

评分范围 0–100，仅代表**本机可见代理/VPN 特征的多少**，不是安全结论，也不判断 VPN 使用是否合规：

- `0`：未发现本地代理/VPN 特征
- `1–24`：轻微迹象
- `25–49`：发现代理特征
- `50–74`：检测到较完整的代理/VPN 链路
- `75–100`：多重特征叠加

## 只读与隐私

- 所有检测均为读取：注册表、网卡、路由表、TCP 表、进程列表、DNS。
- 不写入系统代理、路由、DNS、防火墙或 VPN 配置。
- 不结束、不注入、不拦截任何进程或连接。
- 设置与日志仅保存在本机：
  - `%LOCALAPPDATA%\NetSentry\settings.json`
  - `%LOCALAPPDATA%\NetSentry\history.jsonl`
  - `%LOCALAPPDATA%\NetSentry\netsentry.log`
- 默认不进行任何网络上传。只有手动点击“开始检测”，或主动开启“自动检测出口 IP”后，才会请求公开 IP 查询接口。
- 出口检测只发送公网 IP 查询请求，不上传进程、连接、设备名或日志。
- Ping 和局域网扫描仅在用户点击后执行；局域网扫描只在本机私有网段内发送 ICMP。

出口检测使用的公开接口：

- `ip-api.com`（IP、归属、代理/托管标记）
- `ipinfo.io`（备用归属信息）
- `cloudflare.com/cdn-cgi/trace`（公网 IP、WARP 状态）

接口优先使用 HTTPS；在不支持 HTTPS 的网络环境下会降级为 HTTP，因此只应将它作为辅助判断。

## 已知局限

- 本工具只能看到**本机**留下的痕迹。路由器级透明代理、远程网关、仅存在于浏览器扩展中的代理无法被完整识别。
- 后台守护依赖 Windows Task Scheduler；如果系统策略禁用计划任务，程序仍可通过托盘持续运行，但无法保证登录自动启动或异常重启。
- 计划任务记录的是启用时的程序路径。移动程序目录后，请在设置中关闭再重新开启“后台守护”。
- 部分受保护进程不暴露名称或路径，连接列表可能显示“未知进程”。
- TCP 表会包含 `TIME_WAIT` 等短生命周期条目，偶发显示已结束进程的 PID。
- 代理/VPN 进程匹配基于常见可执行文件名，可能存在误报或漏报；请以“检测发现”中的证据为准。
- 出口 IP 数据库的代理/VPN 标记并不总是准确，动态 IP、云主机和企业 NAT 都可能造成误判。
- 局域网设备可能关闭 ICMP 或开启防火墙，因此扫描结果可能不完整；本工具不会尝试绕过这些限制。
- 本工具不会尝试绕过或隐藏任何网络管理策略。

## 目录结构

```text
NetSentry/
├─ src/
│  ├─ NetSentry.Core/        只读检测引擎、后台线程、Ping/局域网服务
│  └─ NetSentry/             WPF 界面、主题、控件、视图模型
├─ tools/
│  ├─ NetSentry.Probe/       无界面快照诊断工具
│  └─ make_icon.py           图标生成脚本
├─ docs/                     界面预览图
├─ dist/                     发布的 Windows x64 程序
└─ README.md
```

## 版本

- v1.3.0
- 目标框架：.NET 8 / WPF，Windows x64
- 界面：深色主题、可视化首页、Ping/局域网独立页面、Per-Monitor V2 高 DPI、托盘运行
- 后台：独立扫描线程 + 可选计划任务守护

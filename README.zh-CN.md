# ControlCenter

[English](README.md) | 简体中文

[![Build Windows Binaries](https://github.com/hueynak-png/ControlCenter/actions/workflows/build.yml/badge.svg)](https://github.com/hueynak-png/ControlCenter/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Platform: Windows 10/11](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D4.svg)](#系统要求与硬件兼容性)

**ControlCenter** 是一套轻量、零第三方依赖的 Windows 原生桌面控制中心工具集，将电源与游戏模式切换、系统音频/麦克风控制、主副屏硬件亮度调节、无线外设电量监控以及硬件遥测/帧率统计收口至单一系统托盘弹窗中。

项目完全基于 Windows 系统自带的 .NET Framework 4.0 与 WPF 构建，无需 Electron、无需 NuGet 第三方包、不携带未签名内核驱动，四个编译产物合计体积不足 750 KB。

---

## 界面截图

| 控制中心（深色） | 控制中心（浅色） |
| :---: | :---: |
| ![控制中心深色界面](docs/screenshots/cc-dark-main.png) | ![控制中心浅色界面](docs/screenshots/cc-light-main.png) |

| 音频输出切换 | 后台解耦服务管理 |
| :---: | :---: |
| ![音频输出切换](docs/screenshots/cc-dark-audio.png) | ![后台解耦服务管理](docs/screenshots/cc-dark-services.png) |

---

## 核心功能与技术亮点

项目采用“统一总控前端 + 三个独立解耦后台服务”的架构，各子工具既可由 `ControlCenter` 统一托管，也可单独运行：

### 1. ControlCenter (`ControlCenter.exe`)
- **单一托盘收口**：支持自动隐藏三个子工具的系统托盘图标，仅保留一个总控入口；退出总控时可自动恢复子托盘，避免后台服务失联。
- **电源模式一键切换**：首页提供 `在家模式` / `办公外出` / `游戏模式` 大按钮，与 `PowerModeSwitcher` 实时同步。
- **系统音频与全局闭麦**：基于 Windows CoreAudio 快速切换默认播放设备、调节主音量，并支持一键静音默认通讯或全部麦克风。
- **主副屏硬件亮度调节**：主显示器通过 DDC/CI (`dxva2.dll`) 直接调节硬件背光（笔记本自动回退至 WMI 亮度接口），同时支持联动调节桌面副屏亮度与背光开关。
- **实时硬件状态与帧率历史**：实时展示 CPU/GPU 温度、功耗、网络延迟以及近期游戏会话的平均帧率与 1% Low 帧记录。
- **无线外设电量环**：实时同步 `BatteryHub` 的鼠标、耳机、手柄电量状态。
- **中英文双语界面 (`zh-CN` / `en-US`)**：默认跟随 Windows 系统语言，也可在偏好设置中随时切换 `自动 / 中文 / English`。
- **30 秒闪退自愈与统一配置备份**：内置心跳守护，后台子工具异常退出时自动静默拉起；支持一键打包导出/还原全部 4 个工具的 JSON 配置。

### 2. PowerModeSwitcher (`PowerModeSwitcher.exe`)
- **游戏进程自动联动**：独立后台线程 `GameWatcher` 监测游戏进程启停，自动切入游戏模式并在退出后恢复原电源模式。
- **系统性能与显示联动**：自动切换 Windows 电源计划 GUID、调整息屏/睡眠时间、开启 1 ms 高精度多媒体计时器 (`timeBeginPeriod`)、联动勿扰模式、检查显示器最高刷新率，并支持按模式发送 DDC/CI VCP 预设（如亮度/场景模式）。
- **防误触与输入法保护**：基于 `SetWinEventHook` 的游戏英文输入法锁定、三击防误触 `WinKeyGuard`、可选全局快捷键（`Ctrl+Alt+G` / `Ctrl+Alt+L`）以及 `--apply` 命令行 IPC 切换。

### 3. MiniScreen (`MiniScreen.exe`)
- **免厂驱 3.5 寸 USB 副屏驱动**：直接驱动 Turing Smart Screen / TURZX 3.5 寸（480×320）USB 串口副屏（`VID_1A86&PID_5722`），无需安装厂商后台常驻软件。
- **40×32 脏块差分渲染**：按 40×32 瓦片对比帧缓冲变化并仅发送脏区域；当变化面积达到 ≥65% 时自动合并为整帧刷新，兼顾流畅度与串口带宽。
- **零注入硬件与帧率监控**：
  - 基于 Windows ETW (`Microsoft-Windows-DXGI`) 采集游戏帧率与 1% Low 帧（可选 RTSS 共享内存回退），**不向游戏注入任何 DLL**，兼容 CS2 信任模式等严格反作弊环境。
  - CPU 遥测优先使用 AMD Ryzen Master SDK（`Platform.dll`，含 3.0.x ABI 布局保护），未安装或 Intel 平台自动回退至 Windows 性能计数器实时频率与 ACPI WMI 热区温度。
  - GPU 遥测按优先级支持 NVIDIA NVML（`nvml.dll`）、AMD Radeon ADL（`atiadlxx.dll` / `atiadlxy.dll`）以及 Intel Arc / 核显 / 通用 WDDM GPU 性能计数器（3D 负载与专用显存），均按需动态加载，不携带任何第三方二进制。
  - 内置 `AnomalyLogger`，在发生掉帧或网络延迟尖刺时自动记录当时的前 2 名后台高 CPU 占用进程。

### 4. BatteryHub (`BatteryHub.exe`)
- **多协议无线外设电量采集**：支持迈从（MCHOSE）2.4G HID 鼠标、标准蓝牙/BLE 设备 (`DEVPKEY_Bluetooth_Battery`)、Xbox (XInput) / DualSense / DualShock 4 手柄、罗技 HID++ 2.0 以及标准 HID 电池页设备。
- **休眠电量缓存与低电提醒**：无线外设进入休眠后保留最近一次有效电量并标注状态，支持自定义低电量阈值弹窗提醒。

---

## 系统要求与硬件兼容性

- **操作系统**：Windows 10 (1903+) 或 Windows 11 64 位。Windows 11 下自动启用原生 Acrylic 毛玻璃背景。
- **运行环境**：.NET Framework 4.0+（Windows 10/11 系统内置，无需额外安装运行库）。
- **硬件支持说明**：
  - **基础功能**（电源计划、CoreAudio 音频切换、闭麦、WMI 亮度、蓝牙/XInput 电量）：适用于常规 Windows 台式机与笔记本。
  - **桌面显示器亮度与 VCP 预设**：需显示器 OSD 开启 DDC/CI 支持。
  - **GPU 遥测**：支持 NVIDIA（`nvml.dll`）、AMD Radeon（`atiadlxx.dll` / `atiadlxy.dll`）以及 Intel Arc / 核显 / 通用 WDDM GPU（Windows 性能计数器）。
  - **CPU 温度/功耗/频率**：安装 AMD Ryzen Master（`Platform.dll`）时读取精确封装温功耗，Intel 及其他平台自动回退至 Windows 性能计数器（实时频率/负载）与 ACPI WMI 热区温度。
  - **USB 桌面副屏**：可选组件，适配 Turing Smart Screen / TURZX 3.5 寸 480×320 USB 副屏（`CH340` / `VID_1A86&PID_5722`）。
- **权限说明**：
  - `ControlCenter`、`PowerModeSwitcher`、`BatteryHub` 均以普通用户权限运行。
  - `MiniScreen` 仅在启用 ETW DXGI 帧率采集或 AMD Ryzen Master SDK 时需要管理员权限；非管理员状态下会自动降级为基础用户态指标。
  - 项目**不携带也不安装** `WinRing0` 等任何未签名内核驱动。

---

## 下载、安装与使用

1. 前往 [GitHub Releases](https://github.com/hueynak-png/ControlCenter/releases) 下载 `ControlCenter-v1.0.0-win-x64.zip` 与 `SHA256SUMS.txt`。
2. （可选）校验压缩包 SHA-256：
   ```powershell
   Get-FileHash .\ControlCenter-v1.0.0-win-x64.zip -Algorithm SHA256
   ```
3. 将压缩包解压到固定目录（例如 `C:\Tools\ControlCenter`）。
4. 运行 `ControlCenter\ControlCenter.exe`：
   - 首次启动时各模块会自动生成本地 JSON 配置文件（可参考各子目录下的 `*.example.json` 模板）。
   - 如需开机自启，在控制中心的“偏好设置”中开启 **ControlCenter 开机自动启动** 即可由总控统一托管后台工具。
5. 若只需要单个功能，也可直接单独运行 `PowerModeSwitcher.exe`、`MiniScreen.exe` 或 `BatteryHub.exe`。

---

## 源码构建指南

无需安装 Visual Studio、.NET SDK 或恢复 NuGet 包，直接使用 Windows 内置的 .NET Framework 4.0 编译器（`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`）即可编译：

```powershell
git clone https://github.com/hueynak-png/ControlCenter.git
cd ControlCenter
.\build-all.ps1
```

编译成功后将在各子目录生成 4 个可执行文件：
- `ControlCenter\ControlCenter.exe`
- `PowerModeSwitcher\PowerModeSwitcher.exe`
- `MiniScreen\MiniScreen.exe`
- `BatteryHub\BatteryHub.exe`

也可进入任意子目录单独运行对应的 `build.ps1`。

### 运行单元测试

运行零依赖单元测试套件（覆盖跨进程共享内存快照、命名管道、DDC/CI 互斥总线、`PlatformUtil`、核心模型及 4 个示例配置 Schema 校验）：

```powershell
.\run-tests.ps1
```

---

## 技术架构

```text
┌──────────────────────────────────────────────────────────────────────┐
│                        ControlCenter.exe (WPF)                       │
│   单一托盘弹窗 · CoreAudio · DDC/CI 亮度 · 心跳守护 · 统一配置备份      │
└───────────┬──────────────────────┬──────────────────────┬────────────┘
            │ 命名管道 + 共享内存    │ 命名管道 + 共享内存    │ 命名管道 + 共享内存
            ▼                      ▼                      ▼
┌────────────────────┐  ┌────────────────────┐  ┌────────────────────┐
│ PowerModeSwitcher  │  │     MiniScreen     │  │     BatteryHub     │
│ 电源计划、游戏守护、 │  │ TURZX 3.5" 副屏、  │  │ 迈从/BLE/HID++/    │
│ 输入法锁、Win 防误触 │  │ ETW 帧率、硬件遥测  │  │ 手柄电量采集发布    │
└─────────┬──────────┘  └────────────────────┘  └────────────────────┘
          │
          └────── 跨进程 DDC/CI 互斥总线 (Shared/DdcCiBus.cs) ─────────┘
```

- **多进程解耦**：每个后台模块运行在独立进程中，串口通信、HID 轮询或显示器 DDC/CI 响应慢不会阻塞控制中心 UI 或其他模块。
- **跨进程通信 (`Shared/LittleToolsIpc.cs`)**：
  - **内存映射文件 (`Local\...`)**：高频、低开销共享只读状态快照（硬件遥测、帧率历史、当前电源模式、外设电量）。
  - **命名管道 (Named Pipes)**：传输明确控制指令（切换电源模式、调节副屏背光、收口/恢复子托盘、打开原生面板、重载配置）。
- **硬件总线互斥 (`Shared/DdcCiBus.cs`)**：通过跨进程命名互斥量协调 `ControlCenter`（亮度滑块）与 `PowerModeSwitcher`（游戏模式 VCP 预设）的 DDC/CI 访问，防止并发 I²C 通信冲突。

---

## 已知限制

- **界面语言**：`ControlCenter` 主控界面已支持中英双语（自动跟随系统或手动切换）；三个后台子工具的独立原生面板目前仍为简体中文。
- **回退传感器限制**：Intel CPU 或未安装 Ryzen Master 的平台上，CPU 温度取决于主板 BIOS 是否暴露 ACPI 热区，且不借助内核驱动无法读取封装功耗；通用 WDDM GPU 回退模式提供负载与显存占用，不含温度与风扇转速。
- **USB 副屏型号**：`MiniScreen` 当前适配 Turing Smart Screen / TURZX 3.5 寸（480×320）串口副屏。
- **二进制未签名**：Release 产物未进行商业代码签名，首次运行可能触发 Windows SmartScreen 提示（可通过校验 `SHA256SUMS.txt` 或自行执行 `.\build-all.ps1` 源码编译验证）。
- **2.4G 外设协议差异**：各厂商私有 2.4G 鼠标接收器 HID 协议各不相同，当前已支持迈从 2.4G、罗技 HID++ 2.0、蓝牙/BLE、标准 HID 电池页及主流游戏手柄。

---

## 后续路线图

- [x] `ControlCenter` 英文 / 简体中文双语 UI 本地化支持
- [x] 扩展更多 CPU / GPU 原生遥测接口（AMD ADL / Intel 与 WDDM GPU / 非 Ryzen Master 回退）
- [ ] 将英文 UI 本地化扩展至三个独立后台子工具面板
- [ ] 扩充更多 2.4G 无线鼠标/耳机 HID 电量协议适配
- [x] 在 GitHub Actions CI 中接入自动化单元测试（`.\run-tests.ps1`）
- [ ] 随用户规模增长提供 MSI / Winget 安装包支持

---

## 开源许可证与社区贡献

本项目基于 [MIT License](LICENSE) 开源。

欢迎提交 Bug 报告、功能建议与新硬件协议适配 PR。贡献前请先阅读 [CONTRIBUTING.md](CONTRIBUTING.md)；如发现安全漏洞，请遵循 [SECURITY.md](SECURITY.md) 私密上报。

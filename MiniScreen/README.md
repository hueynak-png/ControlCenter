# 桌面副屏（MiniScreen）

专为图灵智显 / TURZX 3.5 寸 USB 副屏（`USB35INCHIPSV2` / `VID_1A86&PID_5722`）打造的极简原生替代上位机，彻底解决原厂上位机内存泄漏、大对象堆膨胀与高占用问题。

## 核心特性

- **零泄漏差分刷屏**：复用固定 RGB565 帧缓冲与 `40×32` 局部脏区块合并下发；当变更面积超过 `65%` 时自动合并为单次整帧推送，无变化帧零串口写入。
- **零反作弊风险硬件采集**：
  - **CPU**：调用本机已安装的 AMD 官方签名 `RyzenMasterSDK` 读取温度、PPT 功耗与核心频率（启动时校验 SDK 主版本防 ABI 变更崩溃；未安装时自动回退显示系统 CPU 总负载）。
  - **GPU**：直调 NVIDIA 驱动自带 `nvml.dll` 读取温度、负载、显存、功耗、风扇与频率。
  - **实时 FPS 与 1% Low**：支持 `ETW DXGI`（管理员权限下免第三方注入即可采集，兼容 CS2 信任模式）与只读 `RTSSSharedMemoryV2` 共享内存双通道。
- **多工具双向联动**：
  - 自动读取 `PowerModeSwitcher` 的配置与共享内存实时状态，进游戏自动切入「游戏硬核」HUD 并展示 `EN` / `WIN` / `FPS` 状态微标；
  - 自动读取 `BatteryHub` 共享内存（`Local\BatteryHub_LiveState_v1`），在副屏顶栏与待机时钟展示无线外设最低电量及充电/低电量告警徽标，并在控制面板中显示详情且支持点击直达 `BatteryHub`；
  - 可在 `MiniScreen` 控制中心首页直接点击「电源模式」大瓷砖反向切换 `PowerModeSwitcher` 模式。
- **异常自动诊断日志**：
  - 平时零磁盘写入，仅在连续网络丢包、Ping 飙高或前台游戏 FPS 骤降 / 1% Low 严重卡顿时记录到 `logs/anomaly.log`；
  - 支持本地网关/公网链路诊断与后台 CPU Top 2 高占用进程抓取。

## 控制面板与主题

- **首页高频控制**：副屏主题切换（`极简仪表` / `游戏硬核` / `极简时钟`）、电源模式快捷切换、实时硬件/FPS 摘要与异常日志入口。
- **偏好设置**：屏幕亮度调节、显示方向（横屏 / 横屏倒置 / 竖屏）、刷新频率（`1 Hz` / `2 Hz`）、智能联动开关（游戏自动切换、熄屏自动切极简时钟、主屏熄屏联动关闭副屏、副屏显示无线外设电量）、异常日志开关与延迟探测节点（`PingHost` 热生效）。

## 配置文件说明

所有配置保存在同目录 `miniscreen.json`（可参考模板 [miniscreen.example.json](miniscreen.example.json)）。
- 如遇到特定桌面/工具软件窗口误触发游戏模式，可在 `ExtraIgnoredDesktopProcesses` 数组中添加进程名（不含 `.exe`）进行排除。

## 单独编译

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

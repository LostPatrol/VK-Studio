# VK Studio

为瓦尔基里 MCVKA05 水冷屏打造的轻量仪表盘，支持 Windows x64。用可视化编辑器编排 480 × 480 的监控画面，关闭编辑器后，显示和测温仍可独立运行。

[**下载 Windows x64 版（ZIP）**](https://github.com/LostPatrol/VK-Studio/releases/latest/download/VK-Studio-win-x64.zip) · [版本说明与校验值](https://github.com/LostPatrol/VK-Studio/releases/latest)

![四套内置预设，上排为系统监控和光轨，下排为轮播与告警的时钟页和晴昼](docs/images/preset-gallery.png)

从左到右、从上到下依次为 [系统监控](themes/dashboard.json)、[光轨](themes/orbit.json)、[轮播与告警](themes/rotation.json)、[晴昼](themes/paper.json)。预览含模拟型号、负载和渲染进度，实际读数由本机传感器和外部数据源提供。

## 常驻开销

| 指标 | 原厂 MythCool | VK Studio 关闭编辑器后 | 实测降幅 |
|---|---:|---:|---:|
| 平均私有工作集 | 302.1 MiB | **3.58 MiB** | 98.8% |
| 平均私有提交量 | 402.5 MiB | **10.63 MiB** | 97.4% |
| 每秒消耗的 CPU 时间 | 67.4 ms | **6.10 ms** | 90.9% |

同一台 Windows 11 主机（Ryzen 9 9950X、RX 9070 XT）分时采样。原厂统计 5 个 MythCool 进程和 HwMonitor64，共 61.7 秒。VK 统计 vk-lcd 和 vk-cpu，共 92.22 秒，使用 1 Hz「系统监控」。两次的主题和前台负载不同，表中仅比较进程开销，不含独立驱动和 GPU 开销。[复测脚本](tests/usage.ps1)

## 下载与使用

从 [Releases](https://github.com/LostPatrol/VK-Studio/releases/latest) 下载 **VK-Studio-win-x64.zip**，无需编译。需要 .NET Framework 4.8 和 [Visual C++ x64 运行库](https://aka.ms/vs/17/release/vc_redist.x64.exe)。请保留原厂配套的 libusb-win32 驱动，CPU 测温需安装 [PawnIO](https://pawnio.eu/)。压缩包不含驱动。

1. 完整解压到固定目录，保持 `build` 和 `themes` 并列，双击 `build\VK-Studio.exe`。
2. 确认水泵和风扇可独立工作，从托盘退出 MythCool。VK Studio 只控制屏幕。
3. 从主题库选择预设，点击「应用到屏幕」，按提示授权 CPU 测温。Ctrl+S 只保存本地草稿。
4. 关闭编辑器后显示和测温继续运行。可在「偏好」开启登录自启。切回原厂前关闭自启并点击「停止显示」。

![Studio 主界面，左侧为页面与图层，中间为实时预览，右侧为组件属性](docs/images/studio.png)

传感器支持取决于硬件与驱动，无法读取时显示 `--`。GIF 和视频需要 PATH 中的 FFmpeg。详见 [Studio 操作指南](docs/studio.md) 和 [主题与命令](docs/themes.md)。

## 实机效果

![瓦尔基里 MCVKA05 显示 CPU、GPU、内存与显存数据](docs/images/lcd.jpg)

## 从源码构建

安装 PowerShell 7、MSVC x64、Windows SDK、MSBuild 和 C# 编译器。在项目根目录运行 `./build.ps1`，脚本会下载并校验依赖。

## 来源

屏幕控制参考 [valkyrie-240-lcd](https://github.com/hogancv/valkyrie-240-lcd)、[LcdFusion](https://github.com/itsmylife44/LcdFusion)、[MS912x 协议说明](https://github.com/codehz/msdisplay/blob/main/ms2160/PROTOCOL.md) 和 [MythCool-Lite](https://github.com/ZGMFX01A/MythCool-Lite)。MIT 许可文本见 `third_party/`。

测温参照 [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) 的传感器定义，使用 [PawnIO.Modules 0.2.12](https://github.com/namazso/PawnIO.Modules/tree/0.2.12) 的 AMDFamily17 和 IntelMSR 模块（LGPL-2.1-or-later）。USB 接口使用 [libusb-win32](https://github.com/mcuee/libusb-win32)（LGPL-2.0-or-later）。分发时须遵守各依赖的许可要求。

主题解析使用 [yyjson 0.12.0](https://github.com/ibireme/yyjson/tree/0.12.0)（MIT）。

## 许可证

© 2026 LostPatrol。VK Studio 的原创代码、内置主题和文档采用 [GNU GPL 第 3 版](LICENSE)（`GPL-3.0-only`），不提供任何担保。第三方组件保留各自的许可。

实拍照片 [lcd.jpg](docs/images/lcd.jpg) © 2026 LostPatrol，保留所有权利，不适用上述开源许可。详见[照片版权声明](docs/images/lcd.jpg.license)。

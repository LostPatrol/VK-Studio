# VK Studio

为瓦尔基里 MCVKA05 水冷屏打造的轻量仪表盘，支持 Windows x64。用可视化编辑器编排 480 × 480 的监控画面，关闭编辑器后，显示和测温仍可独立运行。

![四套内置预设，上排为系统监控和光轨，下排为轮播与告警的时钟页和晴昼](docs/images/preset-gallery.png)

从左到右、从上到下依次为 [系统监控](themes/dashboard.json)、[光轨](themes/orbit.json)、[轮播与告警](themes/rotation.json)、[晴昼](themes/paper.json)。预览含模拟负载和渲染进度，实际读数由本机传感器和外部数据源提供。

## 常驻开销

| 指标 | 原厂 MythCool | VK Studio 关闭编辑器后 | 实测降幅 |
|---|---:|---:|---:|
| 平均私有工作集 | 302.1 MiB | **3.58 MiB** | 98.8% |
| 平均私有提交量 | 402.5 MiB | **10.63 MiB** | 97.4% |
| 每秒消耗的 CPU 时间 | 67.4 ms | **6.10 ms** | 90.9% |

同一台 Windows 11 主机（Ryzen 9 9950X、RX 9070 XT）分时采样。原厂统计 5 个 MythCool 进程和 HwMonitor64，共 61.7 秒。VK 统计 vk-lcd 和 vk-cpu，共 92.22 秒，使用 1 Hz「系统监控」。两次的主题和前台负载不同，表中仅比较进程开销，不含独立驱动和 GPU 开销。[复测脚本](tests/usage.ps1)

## 构建与使用

1. 安装 PowerShell 7、MSVC x64、Windows SDK、C# 编译器与 .NET Framework 4.8。在项目根目录运行 `./build.ps1`，脚本会下载并校验依赖。
2. 保留 PawnIO 和 libusb-win32 驱动。确认水泵、风扇可独立运行后，从托盘退出 MythCool。VK 只控制屏幕。
3. 打开 `build\VK-Studio.exe`，选择主题并编辑。Ctrl+S 保存本地草稿，点击「应用到屏幕」发布，按提示授权 CPU 测温。
4. 可在「偏好」中启用登录自启。切回原厂软件前，先在 Studio 中点击「停止显示」。

![Studio 主界面，左侧为页面与图层，中间为实时预览，右侧为组件属性](docs/images/studio.png)

传感器支持取决于硬件与驱动，无法读取时显示 `--`。GIF 和视频需要 PATH 中的 FFmpeg。详见 [Studio 操作指南](docs/studio.md) 和 [主题与命令](docs/themes.md)。

## 实机效果

![瓦尔基里 MCVKA05 显示 CPU、GPU、内存与显存数据](docs/images/lcd.jpg)

## 来源

屏幕控制参考 [valkyrie-240-lcd](https://github.com/hogancv/valkyrie-240-lcd)、[LcdFusion](https://github.com/itsmylife44/LcdFusion)、[MS912x 协议说明](https://github.com/codehz/msdisplay/blob/main/ms2160/PROTOCOL.md) 和 [MythCool-Lite](https://github.com/ZGMFX01A/MythCool-Lite)。MIT 许可文本见 `third_party/`。

测温参照 [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) 的传感器定义，使用 [PawnIO.Modules 0.2.12](https://github.com/namazso/PawnIO.Modules/tree/0.2.12) 的 AMDFamily17 和 IntelMSR 模块（LGPL-2.1-or-later）。USB 接口使用 [libusb-win32](https://github.com/mcuee/libusb-win32)（LGPL-2.0-or-later）。分发时须遵守各依赖的许可要求。

主题解析使用 [yyjson 0.12.0](https://github.com/ibireme/yyjson/tree/0.12.0)（MIT）。

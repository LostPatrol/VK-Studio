# 主题和运行方式

## 运行与停止

在项目根目录的 PowerShell 7 里执行。CPU 温度与封装功耗由同一提权程序采集。

```powershell
Start-Process .\build\vk-cpu.exe -Verb RunAs -ArgumentList run -WindowStyle Hidden
Start-Process .\build\vk-lcd.exe -ArgumentList 'run','themes/dashboard.json' -WindowStyle Hidden
```

分别使用 `./build/vk-lcd.exe stop` 和 `./build/vk-cpu.exe stop` 停止。也可以在 VK Studio 中操作。上面的命令让显示进程直读主题，若需要从 Studio 随时换主题，优先[从 Studio 启动](studio.md)。显示端独占 LCD，启动前从托盘退出原厂，勿同时启动两个推流端。保留原厂自启时，下次登录仍由原厂启动。

命令 | 用途
---|---
`vk-cpu.exe 600` | 仅测温 600 秒，允许 1～7200 秒
`vk-lcd.exe run theme.json 60` | 实机运行 60 秒，省略秒数则持续运行
`vk-lcd.exe bench theme.json 10 out.bmp` | 同一渲染与转换流程，跳过 USB，保存最后一帧
`vk-lcd.exe probe` | 核对物料码、芯片和端口，需先退出原厂
`vk-lcd.exe test 10 60` | 静态测试卡 10 秒，再显示 60 秒时钟和测温

## 主题示例

UTF-8 JSON 文件最多 1 MiB。背景、图片和数据路径相对于主题文件解析。仅使用可信本地素材。另存为会调整路径，复制主题到另一台电脑时需一并复制素材。

```json
{
  "external": "data.json",
  "ttl": 15,
  "pages": [{
    "name": "简洁",
    "color": "#0A1220",
    "seconds": 15,
    "items": [
      {"type":"text","x":28,"y":30,"w":424,"h":60,"size":40,"text":"{time}"},
      {"type":"text","x":28,"y":125,"w":424,"h":100,"size":64,"key":"cpu.temp","text":"CPU {value}°C","warn":85},
      {"type":"bar","x":28,"y":252,"w":424,"h":12,"key":"cpu.load","color":"#48E4CF"},
      {"type":"text","x":28,"y":310,"w":424,"h":52,"size":26,"text":"{ext.status}"}
    ]
  }]
}
```

## 页面与组件

- 每个主题有 1～16 个页面。普通页按 `seconds` 排序轮播。设 `when` 为数值指标并用 `above` 指定触发值，达到或超过时优先显示首个匹配页。至少保留一个普通页。告警只影响画面。
- `background` 指向静态 PNG、JPEG、BMP 或动态 GIF、MP4、MOV、M4V、MKV、WEBM、AVI。清空后用 `color` 底色。`fit` 取 `cover`、`contain` 或 `stretch`。空 `items` 可全屏显示背景。
- `animation` 可为空或 `wave`、`scan`、`orbit`。动态画面 `fps` 取 1～30，建议从 8～12 开始。视频无声循环，按需启动 FFmpeg。普通仪表盘每秒更新，单页静态图每 2 秒重发。
- `items` 最多 128 层，按从底到顶绘制。左上为原点，`x y w h` 使用 480×480 画布像素。编辑器图层列表最上方为最前层。支持拖放、右下角缩放、方向键微调、Shift 加速、Ctrl+Z / Ctrl+Y 撤销重做。
- `type` 可选 `text` 文字、`rect` 色块、`image` 图片（`file`）、`bar` 进度条、`ring` 圆环、`graph` 最近 60 个样本的曲线。曲线需积累样本。可用 `fillOpacity` 设置曲线下方的同色填充不透明度（0–100），默认 0 仅描线。启用 `gradient: true` 后，填充从曲线处向下渐隐，底部不透明度约为设定值的五分之一。缺失的样本处断开。数值图形使用 `key` 绑定。`min max` 指定范围，`thickness` 设线宽，`track` 设底槽。绑定值达到 `warn` 后从 `color` 切到 `alert`。颜色使用 `#RRGGBB`。
- 文本支持中文和混排。可设置 `font`、`size`、`weight`、`align`（left / center / right）、`decimals`（0～3）。`{value}` 引用当前绑定指标，也可直接在模板中写多个变量。直接修改显示进程读取的 JSON 会自动刷新。Studio 保存独立草稿，使用「应用到屏幕」或选择实时同步进行发布。若主题解析或首帧解码失败，仍保留原主题。媒体文件替换后请再保存一次主题。

变量 | 含义
---|---
`{cpu.name}`、`{gpu.name}` | 主题加载时解析的型号简写，仅限文本。单独使用时按文本框宽度缩小字号。更换硬件后重载主题。
`{cpu.temp}`、`{gpu.temp}` | AMD Tdie 或 Intel 封装温度，以及选中显卡的温度，单位 ℃。使用 AMD 功耗接口时优先复用边缘温度，否则读取 Windows 适配器温度
`{cpu.power}` | CPU 封装平均功耗，单位 W。AMD 与 Intel 按各自 MSR 能量单位计算，约一秒更新。初次采样、跨睡眠的大间隔或计数器不可用时显示 --。
`{gpu.power}` | 所选显卡驱动报告的功耗，单位 W。AMD ADL 优先整卡，独显无整卡读数时按支持情况使用 ASIC 功耗。NVIDIA NVML 读取设备功耗。Intel Level Zero Sysman 使用整卡能量差。不同硬件测量范围有差异，不能直接当作整机功耗。
`{cpu.load}`、`{gpu.load}` | 全机 CPU 非空闲时间占比、选中显卡最忙引擎的利用率，单位 %
`{ram.load}`、`{ram.used}`、`{ram.total}` | 内存占用百分比、已用和总物理内存 GiB
`{vram.load}`、`{vram.used}`、`{vram.total}` | 选中显卡全卡专用显存的占用百分比、驻留量和系统报告的总量 GiB，不含共享内存。按原始字节数计算，显示时才舍入。
`{date}`、`{time}`、`{hhmm}` | 本地日期、时分秒、时分
`{ext.status}`、`{ext.value}` | 外部数据的文本或数值，字段名可自定

其他程序向 `external` 指定的文件写入扁平 JSON，例如 `{"status":"正在渲染","value":42}`。建议写临时文件后原子替换。超过 `ttl` 秒未更新、无文件或解析失败时清空外部值。选择 [轮播主题](../themes/rotation.json) 后可在根目录执行以下命令试用。

```powershell
@{status='测试数据已连接';value=42} | ConvertTo-Json | Set-Content themes/data.json -Encoding utf8
```

## 验证

[离线回归](../tests/features.ps1) 检查编辑器、数据时效、页面选择、热更新和媒体解码，需要 FFmpeg。使用 [usage.ps1](../tests/usage.ps1) 统计常驻进程开销，不含视频解码子进程、驱动和编辑器。

## 为什么保留当前采集方式

- GPU 占用率取 WDDM 全部引擎中最忙的一项。ADL GFX 会漏视频负载，PerfLib 在 1 Hz 和 5 Hz 下都漏过短任务。NODE2 和 DXCore 未能稳定降低开销。混合 ETW 只做过估算，潜在收益不足以抵消额外复杂度。
- AMD 温度和功耗沿用同步读取。PMLog 共享样本存在滞后，收紧时效限制后频繁回退，未能确认整机 CPU 开销不增加。
- 按组件细分 GPU 采样和复用静态帧均未在日常仪表盘上证实稳定收益，保留现有采样逻辑与 SSE2 像素转换。

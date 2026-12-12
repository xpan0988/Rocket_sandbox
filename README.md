# rocket-sandbox（工作代号）

一款 2D 太空火箭沙盒游戏。灵感来自 Spaceflight Simulator：自己拼火箭、发射、入轨；长期目标是从地球一路走向火星和太空殖民，属于近未来的轻度科幻。

> 名字是工作代号，正式名称待定。

**[v0.1.0-alpha.1](CHANGELOG.md) · Windows 11 x86**　[操作指南](docs/play.txt) · [开发路线图](docs/roadmap.md)

![两级火箭从山间发射台起飞](docs/screenshots/launch.png)

| 装配间 | 级间分离后的滑行 | 稳定轨道与远近地点 |
| --- | --- | --- |
| ![调整两级燃料箱与推重比](docs/screenshots/editor.png) | ![上级在大气层外滑行](docs/screenshots/coast.png) | ![地图显示预测轨迹与远近地点](docs/screenshots/orbit.png) |

## 当前状态

**V1 开发中。** 已有可直接操作的 2D 侧视试玩版，支持双级改装、实时驾驶、轨道地图及自动入轨演示。

| 类别 | 状态 |
|---|---|
| 设计方向 | 已确定（见 `docs/design.md`） |
| 架构原则 | 已确定（见 `docs/architecture.md`） |
| 引擎 | 试玩版使用 WinForms / GDI+，长期方案待定 |
| 模拟内核 | C# / .NET 10 原型，双精度 |
| 表现层 | game/ |
| 可运行版本 | Windows 11 x86 图形试玩版 |

## 两级试飞

在 Windows 11 上安装 .NET 10 SDK，用 PowerShell 运行 `./publish-win-x86.ps1`。脚本生成自包含程序，检查撞地重置和演示入轨，导出截图，并生成带版本号的 `artifacts/RocketSandbox-v0.1.0-alpha.1-win-x86.zip`。解压后打开 `RocketSandbox.exe`，按 D 演示，按 E 装配，按 R 重置。手动操作见 [试飞说明](docs/play.txt)。

开发时用 `dotnet run --project game` 运行图形版。也可用 `dotnet run --project src/Sim.Demo` 在本机 SDK 架构运行。试飞器读取 [零件和蓝图](data/stack.json)，单级基准测试保留独立的整船参数。

## 运行模拟测试

安装 .NET 10 SDK，在仓库根目录执行 `dotnet test -c Release`。首次运行需要还原 NuGet 依赖，无需 Godot。

从 [试飞测试](src/Sim.Tests/FlightTests.cs) 中的 `LaunchCoastBurnAndWarp` 可以看到完整输入序列。它使用 [缩小比例示例](data/demo.json)，先垂直起飞，再滑行、转向点火、关机，检查正反两个方向的入轨和加速滑行。改参数时可另存一份 JSON，保留原有回归测试基准。

## 一句话定位

轻度科幻，轻到中度工程，重模拟，高正反馈。核心是沙盒的好玩：造、飞、炸、改。

## 文档

- [`docs/design.md`](docs/design.md)：设计支柱、玩法原则、自动化、表现目标、搁置的想法
- [`docs/architecture.md`](docs/architecture.md)：技术决策、分层、模拟层与表现层的接口草案、分工
- [`docs/roadmap.md`](docs/roadmap.md)：分层路线图，以及 V1 的范围和验收标准
- [`docs/decisions.md`](docs/decisions.md)：决策记录（已定、默认采纳、推迟、待定）

## 平台

V1 仅面向 Windows 11，发布 32 位 x86 程序。单机，不做联机。

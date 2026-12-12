# rocket-sandbox（工作代号）

一款 2D 太空火箭沙盒游戏。灵感来自 Spaceflight Simulator：自己拼火箭、发射、入轨；长期目标是从地球一路走向火星和太空殖民，属于近未来的轻度科幻。

> 名字是工作代号，正式名称待定。

## 当前状态

V1 内核开发中。运行 `dotnet test` 或 `dotnet run --project src/Sim.Demo`。

| 类别 | 状态 |
|---|---|
| 设计方向 | 已确定（见 `docs/design.md`） |
| 架构原则 | 已确定（见 `docs/architecture.md`） |
| 引擎 | Godot 4 + C# |
| 模拟内核 | 未开始 |
| 表现层 | 未开始 |
| 可运行版本 | 无 |

## 一句话定位

轻度科幻，轻到中度工程，重模拟，高正反馈。核心是沙盒的好玩：造、飞、炸、改。

## 文档

- [`docs/design.md`](docs/design.md)：设计支柱、玩法原则、自动化、表现目标、搁置的想法
- [`docs/architecture.md`](docs/architecture.md)：技术决策、分层、模拟层与表现层的接口草案、分工
- [`docs/roadmap.md`](docs/roadmap.md)：分层路线图，以及 V1 的范围和验收标准
- [`docs/decisions.md`](docs/decisions.md)：决策记录（已定、默认采纳、推迟、待定）

## 平台

首发 PC：Windows 和 macOS。单机，不做联机。

# rocket-sandbox

2D 太空火箭沙盒。首发 PC 平台为 Windows 和 macOS，表现层采用 Godot 4 + C#。

**0.3.0-alpha.1 · 首个可玩表现层**。在 Windows 上可以拼装火箭、手动飞行并进入轨道。V1 尚未完成，macOS 实机未验证。详见 [路线图](docs/roadmap.md)。

![装配间](docs/screenshots/workshop.png)

| 侧挂助推起飞 | 地图：圆化点火时的预测线 |
|---|---|
| ![起飞](docs/screenshots/liftoff.png) | ![地图](docs/screenshots/map.png) |
| **轨道上（1000× 加速后）** | **再入等离子体** |
| ![轨道](docs/screenshots/orbit.png) | ![再入](docs/screenshots/reentry.png) |
| **104 个零件、25 台发动机** | |
| ![104 个零件](docs/screenshots/hundred-parts.png) | |

截图来自 `--autotest` 场景，左侧绿色文字是 F3 性能信息。

## 玩游戏

### 安装

1. 安装 [.NET 10 SDK](https://dotnet.microsoft.com/download)。Godot 4.8 的 C# 包只支持 `net10.0`，模拟内核本身仍是 `net8.0`。
2. 下载 **Godot 4.8-stable .NET 版**（不是标准版），来自 [godotengine.org](https://godotengine.org/download) 或 [GitHub Releases](https://github.com/godotengine/godot/releases/tag/4.8-stable)：
   - Windows：`Godot_v4.8-stable_mono_win64.zip`
   - macOS：`Godot_v4.8-stable_mono_macos.universal.zip`
3. 要导出时，再下载同一版本的 `Godot_v4.8-stable_mono_export_templates.tpz`，在编辑器中用「编辑器 → 管理导出模板 → 从文件安装」安装。

开发时使用的版本是 `4.8.stable.mono.official.6b1d9928d`。

### 运行

先在仓库根目录构建一次。这一步会把 `data/` 同步到 `game/data/`：

```sh
dotnet build
```

然后用 Godot 编辑器打开 `game/project.godot` 并按 F5，或者直接从命令行运行（`godot` 指 Godot .NET 版的可执行文件）：

```sh
godot --path game
```

### 操作

所有操作都有屏幕按钮，适合触屏和鼠标。键盘快捷键如下，游戏内按 H 也可以查看。

| 操作 | 键 | 操作 | 键 |
|---|---|---|---|
| 俯仰 | A / D 或 ← / → | 分级 / 点火 | 空格 |
| 油门 + / − | W / S 或 Shift / Ctrl | SAS | T |
| 满油门 / 关闭 | Z / X | 时间加速 + / − | . / , |
| 地图视图 | M（或滚轮缩放） | 放大 / 缩小 | = / − |
| 切换载具 | V | 地面 / 轨道速度 | G |
| 重新发射 | R | 回装配间 | Esc |
| 说明 | H / F1 | 截图 / 性能信息 | F12 / F3 |

装配间：从左侧拖出零件，靠近绿色连接点后松开即可吸附。点选零件后可以拖动或删除（含分支）。把零件拖回零件栏也会删除。顶栏可切换对称模式、撤销重做、保存读取和选择星球尺度。右栏实时显示统计和分级；分级可以拖动芯片、点「移到这里」、提前推后或合并。按 Enter 或「发射」进入发射台。

1–4× 物理加速随时可用。10×–1000× 上轨加速只在内核报告 `CanWarp` 时可用，不可用时 HUD 会说明原因，例如近地点低于大气层顶或发动机仍在工作。

### 导出

```sh
dotnet build
godot --path game --export-release "Windows Desktop" export/windows/RocketSandbox.exe
godot --path game --export-release "macOS" export/macos/RocketSandbox.zip
```

`export_presets.cfg` 用 `include_filter` 把 `data/*.json` 打进 `.pck`，两个平台共用同一套路径。注意：

- 在本机上，Godot 4.8 带 `--headless` 执行导出或 `--import` 会段错误，因此上面的命令不加 `--headless`，执行时会短暂弹出编辑器窗口。
- Godot 的 C# 导出要求 `game/` 下存在 `.sln`，所以仓库保留了 `game/RocketSandbox.sln`。在 `game/` 内单独构建时请写成 `dotnet build RocketSandbox.csproj`。
- macOS 导出包未签名、未公证，没有在 Mac 上运行过。正式分发需要 Apple 开发者账号。

### 自动回归

`game/src/Debug/AutoTest.cs` 通过真实游戏循环运行脚本场景，把日志和截图写到 `--out` 目录：

```sh
godot --path game -- --autotest=orbit --out=<目录>
```

场景包括 `orbit`（示例火箭脚本入轨后 1000× 滑行）、`perf`（104 个零件）、`twr`（推重比 0.6 / 1.13 / 2.24）、`editor`、`warp`、`reentry`、`smoke`。它们使用和玩家相同的命令接口，但不能代替手动飞行。

## 模拟内核

仓库解决方案、测试和 Demo 需要 .NET 10 SDK，独立的 [Sim](src/Sim/Sim.csproj) 目标为 `net8.0`。`RocketSandbox.slnx` 也包含 `game/RocketSandbox.csproj`，它通过 NuGet 获取 Godot 包，不需要 Godot 编辑器即可构建。从仓库根目录运行以下命令，首次还原需要 NuGet 访问。

```sh
dotnet build -c Release
dotnet test -c Release
dotnet run --project src/Sim.Demo -c Release -- scaled
dotnet run --project src/Sim.Demo -c Release -- real
```

不指定场景时默认使用缩小比例地球。看到 `ORBIT` 且进程退出码为 0 表示试飞脚本已执行完成，前台载具满足稳定滑行条件。控制台和回归测试共用 [飞行脚本](data/flights) 与 [零件目录](data/parts/catalog.json)。

Windows 已执行构建、测试和两套脚本。Demo 和测试项目已从 Windows 交叉构建到 osx-arm64 与 osx-x64。macOS 实机待验证。

## 入口

- [架构、模拟接口与表现层结构](docs/architecture.md)
- [试飞与脚本说明](docs/trial.txt)
- [设计](docs/design.md) · [决策](docs/decisions.md) · [路线图和验收](docs/roadmap.md)
- [版本记录](CHANGELOG.md) · [项目版本](Directory.Build.props)

# rocket-sandbox

2D 太空火箭沙盒。首发 PC 平台为 Windows 和 macOS，表现层采用 Godot 4 + C#。

**0.2.0-alpha.1 · V1 模拟内核**。当前仓库可运行无画面试飞。表现层由 Claude / Claude Code 负责，V1 尚未完成。

## 本地运行

仓库解决方案、测试和 Demo 需要 .NET 10 SDK，独立的 [Sim](src/Sim/Sim.csproj) 目标为 `net8.0`。从仓库根目录运行以下命令，首次还原需要 NuGet 访问。

```sh
dotnet build -c Release
dotnet test -c Release
dotnet run --project src/Sim.Demo -c Release -- scaled
dotnet run --project src/Sim.Demo -c Release -- real
```

不指定场景时默认使用缩小比例地球。看到 `ORBIT` 且进程退出码为 0 表示试飞脚本已执行完成，前台载具满足稳定滑行条件。控制台和回归测试共用 [飞行脚本](data/flights) 与 [零件目录](data/parts/catalog.json)。

Windows 已执行构建、测试和两套脚本。Demo 和测试项目已从 Windows 交叉构建到 osx-arm64 与 osx-x64。macOS 实机和 Godot 联调待验证。

## 入口

- [架构、构型与模拟接口](docs/architecture.md)
- [试飞与脚本说明](docs/trial.txt)
- [设计](docs/design.md) · [决策](docs/decisions.md) · [路线图和验收](docs/roadmap.md)
- [版本记录](CHANGELOG.md) · [项目版本](Directory.Build.props)

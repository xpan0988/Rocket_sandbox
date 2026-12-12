# 架构

本文档描述技术架构。已实现接口对应 0.2.0-alpha.1，文末列出尚未验收的目标。

## 总体原则

### 1. 模拟内核与表现层彻底分离

- 模拟内核是一个独立的库，不依赖引擎，可以在没有画面的情况下运行：给定状态和时间，算出下一步状态。
- 后台飞船、时间加速、积木脚本、重放、自动化测试都依赖这一点。
- 表现层（Godot）只负责渲染、输入、界面和音频。

### 2. 两档模拟精度

- **前台**（玩家正在操控的飞船）：完整的刚体物理，零件、推力、阻力都计算。
- **后台**（其他飞船）：按轨道"上轨"计算；点火使用解析或简化模型。
- 两档之间切换时，结果必须一致：飞船切到前台时轨道不能跳变。

### 3. 轨道模型：引力影响球（patched conics）

- 不做 N 体模拟。
- 可预测、可上轨、可时间加速，是自动化和物流管线的前提。
- 代价：没有拉格朗日点，没有多体摄动。
- 2D 不妨碍行星际飞行：霍曼转移和发射窗口在平面内同样成立。

### 4. 数值精度

- 模拟内核全部使用双精度（`double`）。
- 表现层以相机为原点换算为单精度（`float`）。Godot 场景中的坐标始终是"相对相机的位置"。
- 因此使用官方标准版 Godot 即可，不需要自定义的双精度构建。

### 5. 数据驱动

零件、发动机、资源、天体参数、规则常量写在数据文件里，不硬编码。便于加内容、调平衡、未来支持 mod。

### 6. 只做单机

时间加速与多人联机的结合是该类型的已知难题。明确不做联机。

## 技术选型

| 项目 | 选择 | 状态 |
|---|---|---|
| 引擎 | Godot 4 | 已确定 |
| 语言 | C#（模拟内核为独立 .NET 8 类库） | 已确定 |
| 平台 | Windows、macOS | 已确定 |
| 渲染 | 纯 2D | 已确定 |

选择 Godot 的理由：项目中 UI（火箭编辑器、地图视图、机动节点、积木编程）比渲染更重，Godot 的 UI 系统适合；Windows 和 macOS 都是官方支持的平台；开源、无授权风险；轻量，迭代快。

已考虑的替代方案：Unity（可行，SFS 即用 Unity，但授权历史和编辑器体量不理想）、Bevy（未到 1.0，破坏性改动频繁，UI 不成熟）、自研（控制力最强，但大量时间会花在与玩法无关的基础设施上）。

发布备注：正式分发 macOS 版本需要 Apple 开发者账号进行签名和公证。

## 提议的仓库结构

目录约定如下。

```
src/Sim/          模拟内核（.NET 类库，不依赖 Godot）
src/Sim.Tests/    模拟内核的单元测试，可无画面运行
src/Sim.Demo/     跨平台无画面试飞
game/             Godot 项目（表现层：渲染、输入、UI、音频）
data/             零件、天体等数据文件
docs/             设计与架构文档
```

## 分工

| 层 | 负责 |
|---|---|
| 模拟内核（`src/Sim`、`src/Sim.Tests`、`src/Sim.Demo`、`data` 的格式） | Codex |
| 表现层（`game/`） | Claude / Claude Code |
| 接口定义 | 双方共同维护；改动需同步，并更新本文档 |

两边只通过下方定义的接口交互，不修改对方目录。

## 已实现的模拟接口

### 项目引用与驱动

表现层项目可在自己项目的 ItemGroup 中加入 `<ProjectReference Include="../src/Sim/Sim.csproj" />`，路径相对项目文件。Sim 目标为 net8.0，不引用引擎或图形库。调用方负责读取 JSON 文本并随应用分发。下例假定工作目录为仓库根目录。

```csharp
using System.IO;
using System.Linq;
using System.Text.Json;
using Sim;

var catalog = Definition.Catalog(File.ReadAllText("data/parts/catalog.json"));
var earth = JsonSerializer.Deserialize<Planet>(File.ReadAllText("data/scaled.json"))!;
var design = new Blueprint(catalog);
int pod = design.Add("pod");
int tank = design.Add("tank", pod, "bottom");
design.Add("sea", tank, "bottom");
var errors = design.Validate();
if (errors.Count != 0) throw new System.ArgumentException(string.Join(", ", errors));

var sim = new Simulation(earth, design);
sim.Submit(new Command(ActionKind.Stage));
sim.Submit(new Command(ActionKind.Throttle, 1));
Frame frame = sim.Advance(0.02);
var controlled = frame.State.Vessels.FirstOrDefault(v => v.Id == frame.State.Focus);
foreach (var ev in frame.Events)
    System.Console.WriteLine($"{ev.Time} {ev.Kind} {ev.CraftId} {ev.PartId}");
```

启动命令只提交一次。实时调用时每帧传入实际经过秒数，单次 0 至 60 秒。暂停时不推进。Advance 累积不足 0.02 秒的余量，返回当前只读 State、Interpolation（余量与固定步长的比值）及本次所有 Events。若需要严格的相邻两个物理状态，调用方可自行按 50 Hz 累积并缓存 Tick 前后的 State。Tick 返回本次事件，勿与 Advance 重复计时。所有操作在同一线程顺序执行。不要向模拟写回表现层插值结果。

### 坐标和数据格式

- 使用 SI 单位和 double。发射点在惯性系正 X 轴，正角从 X 指向 Y。载具局部 X 指向头部，Y 指向右侧，尺寸 Height 沿 X，Width 沿 Y。位置为地心坐标，角度为弧度。渲染前先减去相机的双精度位置。
- data/parts/catalog.json 定义 Id、Kind、Dry、Width、Height、Cd、Area、Tolerance、Ports。端口 Point 相对零件中心，Angle 为外法线，Radial 区分径向和轴向。拼接时对齐端口位置并反向对齐法线。Capacity 为燃料质量，Sea 和 Vacuum 为海平面及真空推力，Flow 为满油门每秒耗量，Gimbal 为最大摆角，Wheel 为最大反作用轮力矩，Lift 为有效法向力面积，Impulse 为分离冲量。
- Blueprint.Add(type,parent,socket,plug) 返回稳定整数 ID。首个根节点不传 parent。Move(id,parent,socket,plug) 重挂整棵子树，Remove(id) 删除子树。Symmetry(parent,type,2 或 4) 使用左右端口或左右 A/B 两对端口，四重为平面内两组镜像。端口不存在、类型冲突、重复占用及环路会抛异常，编辑器可捕获后拒绝该次操作。Validate() 返回根节点、油路、重叠与分级错误。
- Stages() 默认按分离器深度从外到内分组。可用 CustomStages 指定有序的 ID 数组列表，同组先分离再激活发动机。分离器隔断油路，连通油箱按存量比例供油。Stats(earth.SurfaceGravity) 返回湿质量、首级海平面推重比、局部重心、按阻力和升力面积估算的压心、分级理想海平面及真空 Δv。统计假设每组并联油路分别耗尽，未计转向、阻力和重力损失。
- ToJson() 与 Blueprint.Parse(json,catalog) 使用 Version=1、Nodes、Stages。每个 Mount 包含 Id、Type、Parent、Socket、Plug，Parent=0 为根。无版本旧 Stack 可按内置名称映射迁移，旧自定义参数需要另行转成零件目录。未知版本拒绝读取。构造 Simulation 后蓝图修改不影响正在飞行的实例。
- scaled.json 默认半径 500 km，real.json 对照半径 6371 km。两套预设都开启自转。Atmosphere(position,time) 返回密度、压力、恒温和零额外风速，Surface(position) 单独提供共转速度。TerrainHeight(longitude) 使用星球固连经度；Clearance(position,time) 自动扣除自转和地形。地形为种子控制的周期函数，发射场附近平坦。

### 命令、精度与快照

Submit 接受 Command(ActionKind, Value)，下一物理步边界按提交次序执行。数值越界抛 ArgumentOutOfRangeException。

| Kind | Value 与行为 |
|---|---|
| Throttle | 0 到 1，控制已激活发动机 |
| Pitch | -1 到 1，控制轮力矩与发动机摆动，0 表示释放 |
| Sas | 1 开、0 关，默认关。保持开启时或最后一次俯仰时的惯性角，受实际力矩限制 |
| Stage | 触发下一组，首次点火也需激活分级 |
| Warp | 整数 1 至 4 倍逐步推进。10 至 1000 倍需关机、无俯仰且整条椭圆轨道在大气和地形外，否则回到 1 倍并报告 Rejected |
| Focus | 切换到指定载具 ID，旧前台关机，新前台恢复 1 倍 |

- WorldState 给出 Time、Warp、Focus、Sun、Earth、CanWarp、Vessels 和 Destroyed。Sun 是固定惯性方向。Focus 为 0 时可无载具。分离后用 ID 追踪，不能依赖列表下标。
- VesselState 给出质心 Position、Velocity、Acceleration、Angle、AngularVelocity、Mass、局部 Center、Inertia、Landed、质心相对地形 Height、相对地表 Vertical 和 Horizontal、Air、DynamicPressure、Mach、Heating、Orbit、控制量与 NextStage。Heating 为动压乘相对空速，真空 Mach 记为 0。Engines 含 ID、油门、推力、点火、摆角，Parts 含 ID、类型、世界位置、角度、燃料和存在状态。已摧毁零件保留在全局 Destroyed。
- Precision.Foreground 逐零件计算推力、跨音速阻力、法向力和力矩。四角接触按相对速度判断，低速按完全非弹性接地处理，可再起飞。超限零件移除，分开的子树继承各自质心速度。未模拟柔性关节、轮式滑行或载具间碰撞。
- Precision.Ballistic 使用简化弹道与阻力，后台撞地移除。Precision.Rails 按开普勒椭圆推进。后台再入时恢复弹道计算，近径向退化轨道回退到数值推进。高速上轨时姿态按角速度自由演化。
- Orbit 给出近远地点高度、位置、偏心率和周期，ToPeriapsis 与 ToApoapsis 表示到下一拱点的秒数。开放轨道无远地点或周期，已过近地点时无下一近地点。近圆轨道以当前方向为参考。
- Predict(limit:6000,samples:256) 仅针对前台，按**立即关机**预测，不消耗真实燃料。大气外采样瞬时二体圆锥曲线，未将未来再入阻力计入真空弧段。大气内或径向退化时复制状态、按固定步数值积分到接触或预算上限。Points 为地心坐标，Impact 表示接触或真空曲线与参考球相交，Truncated 表示预算用尽。按需刷新，不在每帧快照中隐式预测。
- Signal 带 Time、Kind、CraftId、PartId 和 Value。点火与关机按发动机发出。Split 的 Value 为新载具 ID。MaxQ 记录一次大气段内首次明显回落前的峰值，Value 单位 Pa，不能预知后续再点火的更大峰值。Rejected 表示无法执行的分级、切换或加速。
- FlightScript 与 Demo 共用 data/flights 中的 JSON，详见 [试飞说明](trial.txt)。确定性回归在同一运行时比较事件和快照，跨 CPU 与系统的数学函数逐位一致性尚未验证。

## 模拟层 → 表现层目标接口（草案）

| 目标 | 状态 |
|---|---|
| 位姿、发动机、零件、环境、轨道和全局时间 | 已实现，单天体通过 WorldState.Earth 标识 |
| 预测轨迹 | 已实现，独立查询 |
| 点火、熄火、耗尽、起飞、着陆、分级、拆分、损毁 | 已实现，夹具松开合并至 Liftoff |
| 最大动压、双向音速、出入大气 | 已实现，最大动压为在线检测 |
| 位置和时间环境查询、六类玩家命令 | 已实现，额外风速保持为零 |
| 真实热通量、跨音速区间起止、独立夹具事件 | 规划中，当前为受热指标、音速穿越和起飞事件 |
| 进入其他天体的引力影响球 | 规划中，V1 只有地球 |
| Godot 联调、表现层手动飞行验收、macOS 实机测试 | 未验证 |

## 表现层（game/）

0.3.0-alpha.1 起，`game/` 是 Godot 4.8 .NET 项目（`Godot.NET.Sdk/4.8.0`，`net10.0`，GL Compatibility 渲染器）。它只引用 [Sim.csproj](../src/Sim/Sim.csproj)，通过 `Submit(Command)` 写入，通过 `Advance()`、`State`、`Frame`、`Predict()`、`TerrainHeight()` 以及 `Blueprint` 的公开方法读取。没有反射，不访问 `internal` 成员，也不复制物理公式。所有图形由代码绘制，没有外部美术资源。

### 场景与节点

`scenes/Main.tscn` 只挂一个 `Main` 节点，其余节点都在代码中创建。

```
Main                      载入数据，切换装配间 / 飞行，F12 截图
├─ Workshop (Control)     零件栏、BuildCanvas、统计、StagePanel、保存与打开
└─ Flight (Node2D)        持有 Simulation，每帧推进并分发事件
   ├─ WorldLayer          天空、星空、视差雾带、星球 LOD 地形与晨昏线、发射塔、云
   ├─ Fx                  烟、蒸汽、尾迹、爆炸碎片（MultiMesh 粒子池）
   ├─ PlumeLayer          尾焰（随环境压强变宽）
   ├─ CraftLayer          按 PartState 逐件绘制载具与残骸
   ├─ GlowLayer           再入等离子体（加色混合）
   ├─ CloudFront          最低云层与雨，盖在火箭前面
   ├─ MapLayer            轨道预测线、Ap / Pe 标记、撞击点、载具图标
   ├─ CameraRig           连续缩放、跟随、推背滞后与震动
   ├─ SoundBank           程序化音频
   └─ Hud (CanvasLayer)   数据面板、油门、分级燃料、触屏按钮、提示、说明
```

`src/Core` 放共用工具：`View`（坐标换算）、`Gfx`（三角扇、条带）、`PartArt`（零件形状）、`UiKit`（主题与大按钮）、`Fmt`（单位格式）、`Controls`（输入映射）、`GameData`（数据读取）。`src/Debug/AutoTest.cs` 是命令行回归脚本，见 README。

### 模拟循环与插值

每帧调用一次 `Advance(min(delta, 0.1))`。内核以固定 `Simulation.Step` 推进，返回的 `Frame.Interpolation` 表示当前时刻落在最后一步内的比例。表现层保存前后两次 `WorldState`，按渲染时刻 `Curr.Time − Step·Warp·(1 − Interpolation)` 对位置、角度和零件位姿插值。`Frame.Events` 逐条处理，只用来触发一次性的效果：点火冲击、分离、爆炸、提示和音效。持续状态（推力、动压、受热）每帧从 `VesselState` 读取。

命令只在玩家输入变化时提交。俯仰只发 -1、0、+1，或触屏 / 自动测试给出的连续值；绝对值小于 0.01 时归零。原因是内核在 `Pitch != 0` 时拒绝 4× 以上的时间加速。

### 坐标换算

模拟坐标是以地心为原点的 `double` 米。表现层从不把绝对坐标交给 Godot。每帧先选定相机中心（`double`），所有点都相对它求差，再乘以像素比例，然后才转成 `float`。所以即使在真实比例地球上，近处零件也是亚毫米精度。`View` 同时保存相机朝上方向 `Up`：火箭视角下取当地垂线，地图视角下逐渐转为固定方向。

屏幕约定是当地「上」朝上、东（顺行方向）朝右。内核的角度正方向是 X→Y，在这一约定下表现为屏幕上的顺时针，所以右键 / D 提交 `Pitch +1`。这与架构文档中「Y 指向右侧」一致，是一次镜像，不改变任何物理量。

### 预测频率

`Predict()` 只在地图因子大于 0.02 时调用。在大气中预测走数值积分，成本约为每零件每步 0.5 µs，所以频率和步数都有预算：

| 情形 | 频率 |
|---|---|
| 大气内 | 5 Hz |
| 真空中发动机工作 | 10 Hz |
| 真空中滑行 | 1 Hz（轨道是解析的） |
| 油门、俯仰、分级、焦点变化 | 下一帧立即重算 |

`limit` 参数自适应：初值为 `clamp(6000 / (0.5·零件数), 150, 3000)`。数值预测超过 6 ms 或被截断时按比例缩小，最低 150 步，最高 6000 步。

### 数据打包

`data/` 位于 `res://` 之外，不复制进仓库的 `game/`。`RocketSandbox.csproj` 的 `SyncSimData` 目标在每次构建前把 `../data/**/*.json` 同步到 `game/data/`（已 gitignore）。运行时 `GameData` 在编辑器中优先读取仓库的 `data/`，导出版读取 `res://data/`。`export_presets.cfg` 用 `include_filter="data/*.json, data/**/*.json"` 把这些文件打进 `.pck`，Windows 与 macOS 共用同一套路径，没有平台分支。导出前先 `dotnet build` 一次，确保 `game/data/` 是最新的。

### 已知限制

- Godot 4.8 在本机 `--headless` 下执行 `--export-release` 或 `--import` 会段错误，带窗口执行正常（见 README）。
- Godot 的 C# 导出需要 `game/RocketSandbox.sln`（Godot 只识别 `.sln`）。仓库根的 `RocketSandbox.slnx` 也包含了 game 项目，`dotnet build` 与 `dotnet test` 不依赖 Godot 编辑器。
- 上节表格中「Godot 联调、表现层手动飞行验收、macOS 实机测试」一行属于内核文档，本次未改动。Windows 联调和手动飞行已完成，macOS 实机仍未验证，详见 [路线图](roadmap.md)。

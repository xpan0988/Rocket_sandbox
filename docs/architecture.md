# 架构

本文档描述技术架构。已实现接口对应内核 0.4.1-alpha.1，文末列出尚未验收的目标。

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
- 目录、端口与物理外形的约定见下文。
- Blueprint.Add(type,parent,socket,plug) 返回稳定整数 ID。首个根节点不传 parent。Move(id,parent,socket,plug) 重挂整棵子树，Remove(id) 删除子树。Symmetry(parent,type,2 或 4) 使用左右端口或左右 A/B 两对端口，四重为平面内两组镜像。端口不存在、类型冲突、重复占用及环路会抛异常，编辑器可捕获后拒绝该次操作。Validate() 返回根节点、油路、重叠与分级错误。
- Stages() 按轴向分离深度排序。侧向分离器隔断液体供给，但不增加轴向深度。芯级和同层侧挂发动机一起激活，下一组抛侧挂，再进入下一轴向级。默认在动力级之后抛整流罩、开伞。可用 CustomStages 指定有序的 ID 数组列表，同组先分离、抛罩，再激活发动机和降落伞。分离器隔断油路，连通油箱按存量比例供油。Stats(earth.SurfaceGravity) 返回湿质量、首级海平面推重比、局部重心、按阻力和升力面积估算的压心、分级理想海平面及真空 Δv。统计假设每组并联油路分别耗尽，未计转向、阻力和重力损失。
- ToJson() 与 Blueprint.Parse(json,catalog) 写出 Version=2、Nodes、Stages，读取版本 1 或 2。每个 Mount 包含 Id、Type、Parent、Socket、Plug，Parent=0 为根。无版本旧 Stack 可按内置名称映射迁移，旧自定义参数需要另行转成零件目录。未知版本拒绝读取。构造 Simulation 后蓝图修改不影响正在飞行的实例。
- scaled.json 默认半径 500 km，real.json 对照半径 6371 km。两套预设都开启自转。Atmosphere(position,time) 返回密度、压力、恒温和零额外风速，Surface(position) 单独提供共转速度。TerrainHeight(longitude) 使用星球固连经度；Clearance(position,time) 自动扣除自转和地形。地形为种子控制的周期函数，发射场附近平坦。

### 0.4 零件目录和构型迁移

[目录](../data/parts/catalog.json) 顶层为 `{"Version":2,"Parts":[...]}`。通过 `Definition.Catalog(json)` 读取，不直接反序列化为数组。旧版裸数组目录会提示不兼容。目录与蓝图的版本独立，飞行脚本外层仍为 1。

| 数据 | 约定 |
|---|---|
| Id、Kind、Dry、Width、Height | 稳定类型 ID、类别、干质量 kg、包围盒宽度与轴向长度 m。载人舱 pod 和探测器 probe 均可作根 |
| Geometry | Shape 取 Cylinder、Cone、Dome、Nozzle、Truss。Top、Bottom 为两端直径，Length 为长度，Exit 为喷管出口直径，单位 m。轴向正端为顶部。外形渲染以这些字段为准，包围盒用于重叠与接触 |
| Ports | 名称映射到 Point、Angle、Radial、Size。只有径向标记相同且标称尺寸相同才允许连接。预览吸附前调用 socket.Matches(plug)。轴向族为 1、2、4 m，标准侧挂口 0.5 m。neck-s 和 neck-l 连接相邻族。twin、cluster 底座使用 bayL 和 bayR 独立挂点 |
| Resources | 由 Resource 键映射到初始量。Liquid 和 Solid 按 kg 计，Electricity 预留。Amount 返回本件推进剂量。未实现电力消耗。Rcs、Dock 和 Solar 仅预留枚举 |
| Sea、Vacuum、Flow、Gimbal、Wheel、Impulse | 海平面和真空推力 N，额定消耗 kg/s，最大摆角 rad，轮力矩 N·m，分离冲量 N·s。液体发动机从本油路取用，Solid 自给，激活后持续燃烧至耗尽或被毁。底座不复制推力，每个发动机独立在安装位置施力 |
| Cd、Area、Lift | 阻力系数、参考面积及尾翼有效升力面积。按来流法向投影的区间并集计算暴露份额，深度使用零件中心排序。属于二维遮挡近似，不解析流场 |
| Tolerance、WaterTolerance、Stroke | 陆地、水面法向速度耐受值 m/s，着陆腿缓冲行程 m |
| CanopyArea、OpenLimit、Inflation | 有效伞面积 m²、动压上限 Pa、半开到全开用时 s。半开使用四分之一有效面积，超限进入 Failed，伞包仍留在船上 |
| MaxTemperature、HeatFactor | 温度上限 K 和受热倍率。由局部动压、相对空速与暴露度驱动，向 288 K 冷却，超温摧毁。隔热罩只保护其实际遮住的部分 |

旧蓝图的同尺寸挂接和显式 Stages 保留，未指定 Stages 时使用新规则。无法匹配的旧端口由 Add 或 Parse 报出两端信息，需添加转接段或换成同尺寸零件。旧 Stack 的 fins 转成对称尾翼。整流罩为顶部末端件，当前不支持在罩内编辑独立载荷。分离时产生两个质量各半的新载具，使用负数零件 ID，不能用它们查原蓝图。

**表现层迁移**。原函数签名保留。两个 [Obsolete] 属性为 `Definition.Capacity → Definition.Resources / Amount`、`PartState.Fuel → PartState.Resources / HasFuel`。旧属性仍提供推进剂量，不含电力。按资源类型汇总时区分固体与液体。根件筛选可读 IsRoot，动力件用 IsMotor，可参与分级的件用 Stageable。旧版只筛 Engine 和 Separator 的面板不会完整展示新动作。

### 命令、精度与快照

Submit 接受 Command(ActionKind, Value)，下一物理步边界按提交次序执行。数值越界抛 ArgumentOutOfRangeException。

| Kind | Value 与行为 |
|---|---|
| Throttle | 0 到 1，控制已激活液体发动机，固体不受影响 |
| Pitch | -1 到 1，控制轮力矩与发动机摆动，0 表示释放 |
| Sas | 1 开、0 关，默认关。保持开启时或最后一次俯仰时的惯性角，受实际力矩限制 |
| Stage | 触发下一组，首次点火也需激活分级 |
| Warp | 整数 1 至 4 倍逐步推进。10 至 1000 倍需关机、无俯仰且整条椭圆轨道在大气和地形外，否则回到 1 倍并报告 Rejected |
| Focus | 切换到指定载具 ID，旧前台液体关机，已点燃的固体继续燃烧，新前台恢复 1 倍 |
| Deploy | 指定降落伞零件 ID，0 表示当前载具所有伞。大气中进入半开，再全开，或超限失效 |
| Jettison | 指定整流罩零件 ID，0 表示首个完整整流罩 |

- WorldState 给出 Time、Warp、Focus、Sun、Earth、CanWarp、Vessels 和 Destroyed。Sun 是固定惯性方向，由发射时刻决定（见下文「0.4.1 发射时刻」）。Focus 为 0 时可无载具。分离后用 ID 追踪，不能依赖列表下标。
- VesselState 给出质心 Position、Velocity、Acceleration、Angle、AngularVelocity、Mass、局部 Center、Inertia、Landed、质心相对地形 Height、相对地表 Vertical 和 Horizontal、Air、DynamicPressure、Mach、Heating、Orbit、控制量与 NextStage。Heating 为动压乘相对空速，真空 Mach 记为 0。Engines 含 ID、油门、推力、点火、摆角，Parts 含 ID、类型、世界位置、角度、燃料和存在状态。已摧毁零件保留在全局 Destroyed。
- Precision.Foreground 逐零件计算推力、跨音速阻力、法向力和力矩。用接触点的法向和摩擦冲量改变平移与旋转，着陆腿外侧足点有缓冲行程。支撑跨过重心投影且低速持续约四分之一秒后进入静止，可再起飞。超限零件移除，分开的子树继承各自质心速度。未模拟柔性关节、轮式滑行或载具间碰撞。
- Precision.Ballistic 使用简化弹道与阻力，后台也按接触耐受判定，固体燃烧时保留施力和力矩。Precision.Rails 按开普勒椭圆推进。后台再入时恢复弹道计算，近径向退化轨道回退到数值推进。高速上轨时姿态按角速度自由演化。
- Orbit 给出近远地点高度、位置、偏心率和周期，ToPeriapsis 与 ToApoapsis 表示到下一拱点的秒数。开放轨道无远地点或周期，已过近地点时无下一近地点。近圆轨道以当前方向为参考。
- Predict(limit:6000,samples:256) 返回前台预测 Points、Impact 和 Truncated。液体按立即关机处理，固体继续消耗。无固体燃烧时，大气外沿瞬时二体曲线采样，未拼接再入阻力。大气内将当前姿态、投影和伞状态合并为一个等效阻力面积，按 0.02 至 0.2 秒自适应步长积分，近地和高阻力时缩步。limit 仍以 0.02 秒为预算单位。不会预测翻滚、升力、未来开伞、结构损毁或后续分级。
- Signal 带 Time、Kind、CraftId、PartId 和 Value。点火与关机按发动机发出。Split 的 Value 为新载具 ID。MaxQ 记录一次大气段内首次明显回落前的峰值，Value 单位 Pa，不能预知后续再点火的更大峰值。Rejected 表示无法执行的分级、切换或加速。
- FlightScript 与 Demo 共用 data/flights 中的 JSON，详见 [试飞说明](trial.txt)。确定性回归在同一运行时比较事件和快照，跨 CPU 与系统的数学函数逐位一致性尚未验证。

### 0.4.1 发射时刻

`new Simulation(earth, blueprint, start = null, launchHour = 12)`。`launchHour` 是 t=0 时发射场（星球固连经度 0，惯性系 +X）的当地太阳时，取值 [0, 24)，越界或非有限值抛 `ArgumentOutOfRangeException`。

- `Simulation.SunFor(hour)` 返回该发射时刻的惯性太阳方向：相位 φ = (12 − hour)·π/12，`Sun = (cos φ, sin φ)`。正午为 (1,0)，与 0.4.0 逐位相同。
- `Simulation.Sun` 与 `LaunchHour` 是只读属性，`WorldState.Sun` 等于 `Simulation.Sun`，整次飞行保持不变。星球按 `Earth.Rotation` 自转，地面上一点的当地太阳时随之推进：经过 1/4 自转周期，发射场从 `launchHour` 变为 `launchHour + 6`。
- `Simulation.LocalHour(position)` 返回惯性位置正下方的当地太阳时（小时，[0, 24)）。当地太阳高度为 `asin(up · Sun)`，其中 `up` 为该点的单位地心方向。
- 飞行脚本 JSON 顶层可选 `LaunchHour`（缺省 12），`FlightScript` 把它传给 `Simulation`。
- 太阳不参与任何受力计算；不同发射时刻下载具状态与事件逐位相同（`SunTests.SunDoesNotChangePhysics`）。

**迁移**：源码兼容，新参数有默认值，不传即为正午。`Simulation` 构造函数多了一个可选参数，直接以二进制引用旧 Sim.dll 的程序需要重新编译。表现层应删除自己的太阳相位，改为构造时传入天气预设的发射时刻，并直接使用 `WorldState.Sun`。

### 0.4.1 目录与示例

- 载人舱 `pod` 的 `Geometry` 改为 `Cone`，顶径 1 m、底径 2 m、长 2 m（原为 2 m 等径 `Dome`）。`Width`、`Height`、端口位置和尺寸不变，旧蓝图照常读取。左右径向挂点仍在包围盒边缘 Y=±1：重叠检查按包围盒计算，挂点内移会让着陆腿与舱体判为重叠。干质量 180 kg、Cd 0.6、Area 1 与耐温 880 K 保持不变。顶端仍为 2 m 标称接口，可以接 2 m 的伞包和鼻锥，外形上会比 1 m 顶面宽。
- 底朝前再入时，2 m 隔热罩在攻角 10° 以内完全遮住锥形舱（`AirTests.ShieldCoversConicalPod`）。
- `Blueprint.Stats` 的压心为各零件 `Cd·Area + Lift` 加权的位置，未计遮挡。核对结果：在本内核的受力模型中，侧向力主要来自暴露零件的阻力与尾翼升力，舱体阻力最大，所以这个估算与实际飞行一致。无尾翼的两级示例压心在重心前方，不开 SAS 时数秒内翻转（`StabilityTests.PressureEstimateMatchesFinlessInstability`）。估算公式未改。
- `data/flights/scaled.json` 与 `real.json` 的两级示例在一级最下方油箱的后侧挂点加了一对尾翼。压心移到重心后方，不开 SAS 时攻角始终保持在 3° 以内（`StabilityTests.ExamplesClimbStablyWithoutSas`），两套脚本仍入轨。

### 0.4 状态、事件和预测预算

- PartState.Resources 为当前资源量，Temperature 为 K，Exposure 为 0 至 1，Heating 为经遮挡的局部受热指标，Compression 为腿压缩量 m，Canopy 为 Packed、Reefed、Open、Failed。FairingHalf 为 0、−1 或 +1，后两者使用原整流罩的左半或右半外形，位置已经是该半片中心。VesselState.Heating 仍是未遮挡的环境指标。
- Simulation.SurfaceAt(星球固连经度) 与接触共用同一地形。TerrainHeight 返回有符号地形，SurfaceSample.Elevation 返回有效接触高度，Water 表示水域，Depth 为水深，Normal 在星球固连坐标系。海平面高度为 0。VesselState.Surface 在质心下方取样，Height 和 Clearance 均相对陆地或水面。低速溅落后随星球静止，Landed 与 Splashed 同时为真，状态显示优先检查 Splashed。没有波浪、浮力平衡或漂流。
- 信号新增 Splashdown、Reefed、Opened、ChuteFailed（Value 为动压）、Overheated（Value 为温度，随后 Destroyed）、FairingReleased（PartId 为原罩 ID）。两个半罩分别有 Split 信号，Value 为新载具 ID。
- 建议大气内先用 5 Hz、limit=1500，油门、伞、分离和焦点变化时立即刷新。高速或姿态变化快时按实测预算提高至 10 Hz。真空滑行 1 Hz 即可。以下为 Windows 本机 Release 无画面样本，未计图形绘制或跨线程调度。

| 样本 | 0.3 基线 | 0.4 实测 |
|---|---:|---:|
| 10 件，30 秒预测 | 1.174 ms | 0.084 ms |
| 100 件，30 秒预测 | 17.050 ms | 0.630 ms |
| 100 件，完整物理步 | — | 0.0904 ms |
| 100 件，编辑并重算统计 | — | 0.0361 ms |

预测基准为 10 km 高度、1,500 步预算、预热后 12 次均值。独立无动力直线样本的 10 秒位置误差为 0.988 m，不代表任意构型的误差上界。物理和编辑测试各预热 200 次、测量 2,000 次。复现命令为 `dotnet test src/Sim.Tests -c Release --logger "console;verbosity=detailed"`。尚未在 macOS 实机和新版 Godot 运行场景复测。

## 模拟层 → 表现层目标接口（草案）

| 目标 | 状态 |
|---|---|
| 位姿、发动机、零件、环境、轨道和全局时间 | 已实现，单天体通过 WorldState.Earth 标识 |
| 预测轨迹 | 已实现，独立查询 |
| 点火、熄火、耗尽、起飞、着陆、分级、拆分、损毁 | 已实现，夹具松开合并至 Liftoff |
| 最大动压、双向音速、出入大气 | 已实现，最大动压为在线检测 |
| 位置和时间环境查询、六类玩家命令 | 已实现，额外风速保持为零 |
| 真实热通量、跨音速区间起止、独立夹具事件 | 规划中，当前为逐件简化温度、音速穿越和起飞事件 |
| 进入其他天体的引力影响球 | 规划中，V1 只有地球 |
| Godot 联调、表现层手动飞行验收、macOS 实机测试 | 未验证 |

## 表现层（game/）

`game/` 是 Godot 4.8 .NET 项目（`Godot.NET.Sdk/4.8.0`，`net10.0`）。它只引用 [Sim.csproj](../src/Sim/Sim.csproj)，通过 `Submit(Command)` 写入，通过 `Advance()`、`State`、`Frame`、`Predict()`、`TerrainHeight()`、`SurfaceAt()` 以及 `Blueprint` 和目录 `Geometry` 的公开成员读取。没有反射，不访问 `internal` 成员，也不复制物理公式。所有图形由代码和着色器生成，没有外部美术资源。画面规则、色板、天气参数和性能预算见 [visual.md](visual.md)，本节只描述实现结构。

### 渲染器

0.5 起使用 **Forward+**（0.3 为 GL Compatibility，决策与比较见 [decisions.md](decisions.md)）。

- `project.godot`：`renderer/rendering_method="forward_plus"`，`rendering_method.mobile="mobile"`，`viewport/hdr_2d=true`。Windows 默认 Vulkan，可用 `--rendering-driver d3d12` 切换；macOS 走 Metal。
- 显卡要求：Vulkan 1.0、D3D12 或 Metal。只支持 OpenGL 的老集显无法启动，0.5 不再提供 Compatibility 回退。
- 全程 2D HDR：只有发光体（太阳、尾焰、等离子体、闪电、信标与泛光灯）输出超过 1.0 的颜色。
- 世界画在 `Flight` 的子视口 `WorldView`（`SubViewport`，`OwnWorld3D`、2D HDR，尺寸跟随根视口的像素尺寸）里，再由一个 `TextureRect` 贴回主视口。后处理在这个子视口的 `WorldEnvironment`（节点名 `Post`）里：画布背景模式，`BackgroundCanvasMaxLayer = 1`，HDR 阈值 1.0 的泛光（第 1、3、5 级，Softlight 混合），AgX 色调映射。`WorldEnvironment` 作用于所在视口的全部画布层，所以地图和 HUD 留在主视口，不受泛光、色调映射和曝光影响，夜间曝光升高时界面亮度不变。曝光 `Env.Exposure` 随场景亮度缓慢适应，破云和昼夜切换时会短暂过冲。
- 灯光：一个 `DirectionalLight2D`（太阳）加最多 12 个 `PointLight2D`（尾焰，超出时按推力取最大的几个）。灯光只作用于 `PartArt.LightBit` 层，即零件、装配间零件和受光的烟雾，不照亮天空和地形着色器（它们自己读环境状态着色）。
- `--autotest=lab` 输出 HDR 阶梯、泛光、色调映射和法线光照的自检图，日志里记录实际的渲染方法、驱动和 API 版本。

### 环境状态

`src/Visual/Env.cs` 是每个飞行唯一的环境状态。每帧在插值之后由 `Env.Update` 计算一次，再写入 `project.godot` 中声明的全局着色器参数。所有着色器通过 `shaders/env.gdshaderinc` 读取同一份数据，CPU 绘制的图层（地形剖面、发射台、烟雾、零件）读 `Flight.Env` 的同名字段，所以太阳、云量和雾在各层之间不会对不上。

| 全局参数 | 内容 |
|---|---|
| `env_view` | 相机屏幕中心（px）、每米像素、视图“上”的世界角 |
| `env_cam` | 相机高度、当地“上”与屏幕“上”的夹角、星球固连经度偏移、沿轨云坐标 |
| `env_planet` | 半径、标高 H、大气层顶高度、地形振幅 |
| `env_disc` | 行星圆盘屏幕圆心与半径、`Globe`（剖面 → 圆盘的交接系数） |
| `env_sun` | 太阳相对屏幕“上”的角度、焦点处太阳高度余弦、太阳屏幕方向 |
| `env_sun_color` | 焦点处直射光（HDR），`a` 为云的透射 `CloudShade` |
| `env_ambient` | 天空环境光颜色，`a` 为相机处夜间系数 |
| `env_cloud` | 云量、云底、云厚（已按 H 缩放）、雾 |
| `env_weather` | 霾、雨、闪电闪光、风 |
| `env_time` | 模拟时间、真实时间、星球种子、高度比例 H / 8.5 km |
| `env_tint` | 天气光色修正与光强修正 |

`Weather`（`src/Visual/Weather.cs`）是六个预设和“随机”。天气只影响画面。装配间顶栏和发射台都可以切换，发射后锁定；随机天气的种子写入日志。

### 发射时刻、夜间与镜头（0.5.1）

- 发射时刻：`Flight` 构造 `Simulation` 时传入当前天气预设的 `LaunchHour`，`Env` 直接用 `WorldState.Sun`。0.5.0 的表现层太阳相位（`Env.Phase`、`Env.LaunchPhase`）已删除。发射台上分级前切换天气，若发射时刻不同，`Flight.SetWeather` 用同一蓝图和起始状态重建模拟；`Flight.Staged` 之后天气锁定，选择框隐藏。
- 夜间底光与曝光下限：见 [视觉规范](visual.md) 第 2 节第 4 条。`Env.NightFloor` 在天气修正之后加到环境光上；目标曝光只按自然光计算，限制在 `[1, Env.MaxExposure = 4.5]`。
- 镜头：着陆后默认占屏 0.52（飞行中 0.42）。5 km 以下地面线压到屏幕高度约 74%，避免地面占半屏。伞衣展开时，相机对准“载具与最远伞顶”的中点，缩放上限保证两者都在屏幕高度的 60% 以内（`CameraRig.CanopyCrown`）。
- 事件提示：左列固定区域（飞行数据面板下方、油门面板上方），新提示在下，半透明深色底、左侧彩色边，按寿命淡出，最多 4 条。不再压在太阳或火箭上。
- 装配间：顶栏和分级卡片的工具按钮可以换行，右栏内容宽 330 px，1600×900 与 1280×720 下统计和分级完整可见（`--autotest=editor` 两种尺寸各拍一张）。
- 发射台：甲板与地面齐平，剖面显示地基、模板缝、导流槽槽壁、楔形导流器和两侧支座。近地形剖面分为草皮、表土、黏土、砾石、层状岩石和深层基岩，层间有暗缝，随深度明显变暗。
- 再入等离子体：每个零件的迎风光斑按零件包围盒在气流方向的投影定大小；激波层（机体到激波线之间）整体填充发光气体，激波位置按投影外形计算。

### 场景与节点

`scenes/Main.tscn` 只挂一个 `Main` 节点，其余节点都在代码中创建。子节点的添加顺序就是绘制顺序（从后往前），与 visual.md 第 4 节的图层表一一对应。

```
Main                         载入数据，切换装配间 / 飞行，F12 截图，持有当前天气
├─ Workshop (Control)        零件栏、BuildCanvas、统计、StagePanel、天气选择、保存与打开
└─ Flight (Node)             持有 Simulation 与 Env，每帧推进、插值并分发事件
   ├─ WorldView (SubViewport)   世界与后处理，经 TextureRect 贴到主视口；以下到 FrontLayer 都在其中
   ├─ Post (WorldEnvironment)   泛光、AgX 色调映射与自适应曝光，只作用于 WorldView
   ├─ Sun (DirectionalLight2D)  太阳，只照亮 LightBit 层
   ├─ WorldLayer                1–6 层
   │  ├─ Sky                    sky 着色器
   │  ├─ Planet                 planet 着色器
   │  ├─ Ridge0、Ridge1         ridge 着色器，两层远山
   │  ├─ CloudBack              cloud 着色器，后云层
   │  ├─ TerrainLayer           近地形剖面（ground）与水面（water），CPU 条带
   │  └─ PadLayer               发射台与塔架
   ├─ Smoke (Fx)                烟、蒸汽、凝结雾丝（MultiMesh，smoke 着色器）
   ├─ Plumes (PlumeLayer)       尾焰条带（plume）与最多 12 个 PointLight2D
   ├─ Crafts (CraftLayer)       按 PartState 逐件绘制载具与残骸（hull）
   ├─ Vapour (VapourLayer)      跨音速凝结环（vapour）
   ├─ Sparks、Shards (Fx)       火花、火球、再入拉丝与爆炸碎片（spark，加色）
   ├─ Glow (GlowLayer)          再入等离子体与炽热蒙皮（glow，加色）
   ├─ FrontLayer                前云层（cloud 前景参数）、雨、雾、闪电（weather）
   ├─ MapLayer（主视口）        轨道预测线、Ap / Pe、撞击点、载具图标
   ├─ Hud（主视口，CanvasLayer 10） 数据面板、油门、分级燃料、触屏按钮、天气选择、说明、F3 性能信息
   └─ SoundBank                 程序化音频
```

`CameraRig` 和 `Pose` 是普通类，不是节点：前者负责连续缩放、跟随、推背滞后与震动，后者保存插值后的零件位姿。

`src/Core` 放共用工具：`View`（坐标换算）、`Gfx`（三角扇、条带）、`PartArt`（按目录 `Geometry` 生成零件外形、法线和材质 UV）、`UiKit`（主题与大按钮）、`Fmt`（单位格式）、`Controls`（输入映射）、`GameData`（数据读取）。`src/Visual` 放 `Env` 和 `Weather`。`src/Debug` 放 `AutoTest`（命令行回归与截图矩阵，见 README）和 `RenderLab`（渲染器自检）。

### 图层系统

- 全屏图层（天空、行星圆盘、远山、云、天气）都是 `ShaderRect`：一个铺满视口的 `ColorRect`，材质为 `res://shaders/<名字>.gdshader`，只读全局参数和少量 uniform。它们不随相机移动，世界位置由着色器从 `env_view`、`env_cam` 反算。
- 近景图层（地形、水、发射台、零件、尾焰、粒子）由 CPU 生成相对相机的 `float` 几何，再交给对应着色器着色。
- 按相机高度的交接（发射台 → 低空 → 云中 → 高空 → 轨道 → 地图）全部是 smoothstep 系数，写在 `Env` 里（`Globe`、`CloudShade`、`Night` 等），各层读同一个系数，没有单独的开关。
- 行星圆盘边缘严格等于内核地形；向内交给星球固连坐标中的二维大陆场，避免一维剖面扫掠产生的同心环。
- 粒子（`Fx`）是 MultiMesh 池：每个实例带变换、颜色和自定义数据 `(寿命进度, 种子, 种类, 炽热度)`。烟按种类区分排气、蒸汽和凝结雾丝；火花分圆点和沿速度拉长的拉丝。排气烟按飞过的距离补点，从火焰末端生成，速度接近当地空气；炽热度按 `exp(-age/冷却时间)` 衰减，供着色器画出刚离开火焰的橙红余热。池满时回收最老的粒子。真空中不生成烟。
- 调试：`--autotest=shots --hide=Sky,CloudBack,...` 按节点名隐藏图层（包括 WorldView 中的节点），用于逐层核对。`--scenes=fxpad,sonic,vacuum` 是不在截图矩阵里的特效近景：起飞烟柱、跨音速凝结环和真空尾焰。

### 着色器

| 文件 | 图层 | 作用 |
|---|---|---|
| `env.gdshaderinc` | — | 全局参数声明与共用函数（坐标反算、太阳、雾、空气透视） |
| `sky` | 1 | 近似瑞利 + 米氏散射、日出日落、太阳圆盘、行星阴影、云量变灰、星空 |
| `planet` | 2 | 球面着色、晨昏线、海面反光、大块陆海、云、大气边缘 |
| `ridge` | 3 | 两层远山剪影，取自放大的内核地形，带空气透视 |
| `cloud` | 4、10 | 二维云体、向太阳步进的自阴影、银边、雷暴云内闪光；前后两层共用 |
| `ground` | 5 | 地形剖面材质（草、土、岩层），按太阳、环境光和雾着色 |
| `water` | 5 | 波纹、菲涅耳、太阳镜面、天空反射 |
| `smoke` | 6 | 噪声卷积的团状烟，按年龄侵蚀；由噪声梯度求法线，环绕漫反射与自阴影，受太阳、环境光和最多 8 个尾焰灯照亮；炽热度画出橙红余热 |
| `plume` | 7 | 域扭曲噪声、势核、马赫盘与激波节、剪切层、煤油的二次燃烧、固体颗粒闪烁、逐帧轻微闪动；稀薄大气中变成无边界的宽钟形 |
| `hull` | 8 | 零件法线、漆面 / 金属 / 烧蚀材质，接 2D 光照 |
| `vapour` | 8 | 跨音速凝结环：以载具半径为单位的条带，激波面锐利，沿气流拉丝消散，按太阳和环境光着色 |
| `spark` | 9 | 加色：带噪声的火球、拉丝（再入烧蚀、爆炸碎片），亮度乘炽热度 |
| `glow` | 9 | 加色 HDR：再入等离子体（visual.md 中的 `plasma`）与炽热蒙皮 |
| `weather` | 10 | 雨线、地面雾、闪电闪光 |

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
- Forward+ 需要 Vulkan、D3D12 或 Metal，没有 OpenGL 回退。macOS 上 Metal 与 Vulkan（MoltenVK）已在 Apple M5 实测，Intel Mac 未测。
- 天气只影响画面：内核里没有风，烟柱和云的漂移不会推动载具。
- 再入截图场景 `reentry` 开 SAS 只是为了截图。不开 SAS 时返回舱再入会在约 41 km 以下翻滚，这是已知的内核问题，尚未修复（见 [路线图](roadmap.md)）。

### 技术债

- **发光层里渐变 alpha 的图形显示为黑色楔形（未确诊）。** 现象：0.5.0–0.5.1 开发中，再入场景隔热罩前方、等离子体外壳内侧出现边缘锐利的黑色楔形，星星不可见；关掉零件迎风光斑（逐顶点 alpha 从约 0.45 渐变到 0 的三角带）后消失，改成恒定 alpha 后也消失。绕开方法：`GlowLayer` 的迎风光斑改为三角扇，渐隐放在 RGB 里、alpha 固定为 1（加法混合下效果相同）；激波层另用三角扇整体填充。复查时取样楔形内像素为 (1,2,4)，与周围天空相同，即楔形至少部分是“该亮的地方没有光”（隔热罩处受热低于发光阈值、着陆腿把激波推远），不一定是混合错误；但渐变 alpha 与恒定 alpha 的结果差异没有完全解释。可能原因：`glow.gdshader` 用 `blend_add`（直通 alpha，`dst + src·a`），HDR 2D 下逐顶点颜色或 alpha 的处理与预乘假设不一致；试过 `blend_premul_alpha` 且输出 alpha 0，现象不变，已撤回。待在最小复现场景中分别比较直通与预乘混合后确诊。

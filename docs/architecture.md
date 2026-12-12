# 架构

本文档描述技术架构。已实现接口对应 0.4.0-alpha.1，文末列出尚未验收的目标。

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

- WorldState 给出 Time、Warp、Focus、Sun、Earth、CanWarp、Vessels 和 Destroyed。Sun 是固定惯性方向。Focus 为 0 时可无载具。分离后用 ID 追踪，不能依赖列表下标。
- VesselState 给出质心 Position、Velocity、Acceleration、Angle、AngularVelocity、Mass、局部 Center、Inertia、Landed、质心相对地形 Height、相对地表 Vertical 和 Horizontal、Air、DynamicPressure、Mach、Heating、Orbit、控制量与 NextStage。Heating 为动压乘相对空速，真空 Mach 记为 0。Engines 含 ID、油门、推力、点火、摆角，Parts 含 ID、类型、世界位置、角度、燃料和存在状态。已摧毁零件保留在全局 Destroyed。
- Precision.Foreground 逐零件计算推力、跨音速阻力、法向力和力矩。用接触点的法向和摩擦冲量改变平移与旋转，着陆腿外侧足点有缓冲行程。支撑跨过重心投影且低速持续约四分之一秒后进入静止，可再起飞。超限零件移除，分开的子树继承各自质心速度。未模拟柔性关节、轮式滑行或载具间碰撞。
- Precision.Ballistic 使用简化弹道与阻力，后台也按接触耐受判定，固体燃烧时保留施力和力矩。Precision.Rails 按开普勒椭圆推进。后台再入时恢复弹道计算，近径向退化轨道回退到数值推进。高速上轨时姿态按角速度自由演化。
- Orbit 给出近远地点高度、位置、偏心率和周期，ToPeriapsis 与 ToApoapsis 表示到下一拱点的秒数。开放轨道无远地点或周期，已过近地点时无下一近地点。近圆轨道以当前方向为参考。
- Predict(limit:6000,samples:256) 返回前台预测 Points、Impact 和 Truncated。液体按立即关机处理，固体继续消耗。无固体燃烧时，大气外沿瞬时二体曲线采样，未拼接再入阻力。大气内将当前姿态、投影和伞状态合并为一个等效阻力面积，按 0.02 至 0.2 秒自适应步长积分，近地和高阻力时缩步。limit 仍以 0.02 秒为预算单位。不会预测翻滚、升力、未来开伞、结构损毁或后续分级。
- Signal 带 Time、Kind、CraftId、PartId 和 Value。点火与关机按发动机发出。Split 的 Value 为新载具 ID。MaxQ 记录一次大气段内首次明显回落前的峰值，Value 单位 Pa，不能预知后续再点火的更大峰值。Rejected 表示无法执行的分级、切换或加速。
- FlightScript 与 Demo 共用 data/flights 中的 JSON，详见 [试飞说明](trial.txt)。确定性回归在同一运行时比较事件和快照，跨 CPU 与系统的数学函数逐位一致性尚未验证。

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

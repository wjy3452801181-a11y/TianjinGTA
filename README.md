# 天津海河九桥 3D 驾驶沙盒原型 (TianjinGTA · Unity 6 URP)

基于 **Unity 6 (`6000.3.30f1`) + Universal Render Pipeline (URP 17.3.0)** 构建的低多边形城市驾驶与警追沙盒原型，地图取自天津海河九桥核心区 `3.75km × 3.75km` 的 OpenStreetMap 矢量数据。

## 功能概览

- **三维多层路网与分块城市（`Assets/Scenes/HaiheOSM.unity`）**
  - 离线 Python 脚本将 OSM 道路、水域和建筑轮廓清洗为 `15 × 15`（225 个 `250m` 区块）分块数据，包含 **8,126 个三维路网节点**、双层金钢桥（`+11.5m` 上层高架 / `+4.4m` 下层跨河桥）以及五经路、海河东路等下穿隧道。
  - 编辑器烘焙器按每 5 个区块分包输出视觉与物理网格（单文件 `< 8 MB`，便于普通 Git 直接推送 GitHub），生成 6 类街区程序化 PBR 贴图（漫反射、法线、光滑度、夜间窗户自发光）与九座海河跨河桥的标志性装饰结构。
- **载具物理、社会车流与合成音效**
  - 4 轮射线悬架（Raycast Suspension）车辆控制器，支持爬高架坡道、下穿地道、手刹漂移、碰撞扣血与报废跳车。
  - 6 种程序化拼装车型（街跑、双拼出租车、新能源轿车、SUV、面包车、警车），在玩家周围环形视距流式刷新约 26 辆社会车流，支持按 `F` 键换乘。
  - 纯代码 PCM 波形合成引擎循环音、漂移胎噪、警笛与碰撞/事件提示音，无外部音频文件依赖。
- **警追封桥、昼夜切换与基础任务循环**
  - 3 星通缉系统：警车按二叉堆 3D A* 寻路追逐；2 星及以上在最近跨河桥设置路障并封锁桥面节点。
  - 3 条跨河计时任务（`G` 键接取，封桥时自动重算绕行 GPS 路线）、3 处安全屋（修车与非近身追捕下消星）、低速被围捕读条归案（BUSTED）。
  - `N` 键切换白昼 / 黄昏 / 夜景（运行时克隆材质实例，不改写磁盘上的 `.mat` 资产）；左下角 `1024×1024` 旋转小地图（`M` 键两档缩放）与 uGUI HUD。

---

## 快速运行

1. 使用 Unity Hub 打开 `TianjinGTA` 目录（Unity `6000.3.30f1`）。
2. 打开 `Assets/Scenes/HaiheOSM.unity`，点击 **▶ Play**（玩家、车辆、相机与各系统由 `GameBootstrap` 在运行时统一创建）。

### 编辑器菜单（顶部 `TianjinGTA`）

- `0. 初始化或修复 URP 管线配置 (Setup URP)`
- `1. 烘焙海河九桥 3.75km 3D 场景 (Build HaiheOSM)`
- `2. 生成白昼与夜景预览截图 (Capture HaiheOSM Docs)`

### 命令行烘焙与自动化测试（需先关闭已打开的 Unity 编辑器）

```bash
U="/Applications/Unity/Hub/Editor/6000.3.30f1/Unity.app/Contents/MacOS/Unity"

# 1. 重新烘焙场景与分包网格
"$U" -batchmode -nographics -quit -projectPath "$PWD" \
     -executeMethod TianjinGTA.EditorTools.OsmSceneBuilder.BuildHaiheOsmScene \
     -logFile /tmp/unity-build.log

# 2. 运行全部 14 条 PlayMode 自动化测试
"$U" -batchmode -projectPath "$PWD" -runTests -testPlatform PlayMode \
     -testResults /tmp/test-results.xml -logFile /tmp/unity-test.log

# 3. 离线渲染预览图至 Docs/
"$U" -batchmode -quit -projectPath "$PWD" \
     -executeMethod TianjinGTA.EditorTools.OsmMapCapture.CaptureAll \
     -logFile /tmp/unity-capture.log
```

### 离线 OSM 数据重生成（仅修改地图范围或高程规则时需要）

```bash
python3 Tools/osm_pipeline/fetch_osm.py
python3 Tools/osm_pipeline/build_city_data.py
python3 Tools/osm_pipeline/render_diagnostics.py
```

---

## 操作键位

| 按键 | 功能 |
|---|---|
| `W A S D` | 步行移动 / 车辆油门、转向与倒车 |
| 鼠标 / `Esc` | 视角环绕 / 解锁鼠标光标 |
| `F` | 上下车 / 拦截并接管附近的社会车辆 |
| `空格` / `Shift` | 脚刹 / 步行加速跑 & 驾驶手刹漂移 |
| `G` | 接取或切换下一条跨河任务 |
| `N` | 切换白昼 / 黄昏 / 夜景预设 |
| `M` | 切换小地图视距（330m / 900m） |
| `T` / `Y` / `R` | 调试用：升至 2 星封桥 / 升至 3 星 / 清空通缉 |
| `H` | 显示或隐藏底部键位提示栏 |

---

## 目录结构

```
TianjinGTA/
  Tools/osm_pipeline/            离线 OSM 抓取、三维路网/分块几何导出与小地图底图生成脚本
  Assets/CityData/HaiheCore/     导出的分块 JSON、持久化 RoadGraphAsset 与分包烘焙网格 (< 8 MB/包)
  Assets/Resources/              1024×1024 小地图底图 (HaiheMinimap.png)
  Assets/Scripts/
    Core/                        GameBootstrap 运行时唯一入口与 URP 材质辅助类
    World/                       三维分层 RoadGraph（二叉最小堆 A*）、昼夜控制器与 JSON 数据结构
    Vehicles/                    四轮射线悬架物理、程序化车模生成、灯光烟雾特效与社会车流 AI
    Police/                      3D 寻路警车 AI 与 3 星通缉封桥管理
    Player/                      角色步行/上下车控制与第三人称防穿墙相机
    Gameplay/                    安全屋、被捕/报废会话循环与跨河任务管理
    Audio/                       PCM 程序化实时合成音效
    UI/                          旋转小地图与 uGUI HUD
    Editor/                      URP 配置、程序化 PBR 贴图烘焙、九桥装饰生成、场景烘焙与截图工具
  Assets/Tests/PlayMode/         14 条 PlayMode 测试（HaiheOsm 6 条 + 玩法/性能/防泄漏 8 条）
```

---

## 当前已知限制与后续演进方向

1. **车辆模型**：当前为代码放样生成的程序化低模（`VehicleMeshBuilder.cs`），造型精度有限，后续建议替换为 Blender / 外部低模车辆资产。
2. **编辑器烘焙脚本结构**：`OsmSceneBuilder.cs` 目前仍集中了材质、道路、建筑、地标构建逻辑，后续可按职责拆分并为社会车流引入对象池。
3. **核心追逐玩法深度**：当前仅有 3 条固定跨河计时任务，围绕九桥多层桥面与下穿地道的警方围堵手段、脱离视线消星等机制仍有较大深化空间。

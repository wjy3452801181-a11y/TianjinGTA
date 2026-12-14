using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using TianjinGTA;

namespace TianjinGTA.Tests
{
    /// <summary>
    /// M2 + M3 核心体验与完整玩法循环 6 条自动化回归测试（针对 HaiheOSM.unity）：
    /// 1. 津门动态社会车流生成与玩家当街抢车接管
    /// 2. 车辆耐久扣血、浓烟特效与报废 (WRECKED) 紧急弃车闭环
    /// 3. 警方近身低速围捕读条 (BUSTED) 与最近安全屋满血复活发车
    /// 4. 跨河急件任务开启、封桥动态 3D A* GPS 绕行与送达赏金结算
    /// 5. 海河九桥地标剪影与白昼/黄昏/海河夜景万家灯火自发光联动
    /// 6. 1024px 旋转战术雷达小地图、uGUI HUD 与零资产程序化合成音效就绪
    /// </summary>
    public class M2M3GameplayPlayModeTests
    {
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            SceneManager.LoadScene("HaiheOSM", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForSeconds(0.45f);
        }

        [UnityTest]
        public IEnumerator 社会车流流式生成且支持玩家抢车接管()
        {
            var tm = TrafficManager.Instance;
            var player = Object.FindAnyObjectByType<PlayerController>();
            var wanted = WantedSystem.Instance;
            Assert.IsNotNull(tm, "缺少 TrafficManager");
            Assert.IsNotNull(player, "缺少 PlayerController");
            if (wanted != null) wanted.StartAtLevel(0);

            float wait = 0f;
            while (tm.ActiveTraffic.Count < 3 && wait < 2.5f)
            {
                wait += 0.1f;
                yield return new WaitForSeconds(0.1f);
            }
            Assert.GreaterOrEqual(tm.ActiveTraffic.Count, 3, "真实 3D 街区未正常生成市民社会车流");

            TrafficCarAI targetAi = tm.ActiveTraffic[0];
            Assert.IsNotNull(targetAi);
            CarController targetCar = targetAi.Car;
            Assert.IsNotNull(targetCar);

            Vector3 startTrafficPos = targetCar.transform.position;
            yield return new WaitForSeconds(1.2f);
            Assert.Greater(Vector3.Distance(startTrafficPos, targetCar.transform.position), 1.0f,
                "社会车辆 AI 未沿 3D 路网行驶");

            // 玩家下车并当街抢夺这辆天津街车
            player.ExitVehicle();
            yield return null;
            Assert.IsNull(player.Vehicle);

            player.transform.position = targetCar.transform.position - targetCar.transform.right * 1.8f;
            player.EnterVehicle(targetCar);
            yield return null;

            Assert.AreEqual(targetCar, player.Vehicle, "玩家未能成功接管社会车辆");
            Assert.IsNull(targetCar.GetComponent<TrafficCarAI>(), "抢车后未剥离原有 TrafficCarAI 组件");

            player.enabled = false;
            Vector3 p0 = targetCar.transform.position;
            targetCar.SetInput(1f, 0f, false);
            yield return new WaitForSeconds(1.5f);
            Assert.Greater(Vector3.Distance(p0, targetCar.transform.position), 4.0f, "抢夺接管后的街车无法正常加速行驶");
        }

        [UnityTest]
        public IEnumerator 车辆碰撞扣血与报废紧急弃车闭环()
        {
            var session = GameSessionManager.Instance;
            var player = Object.FindAnyObjectByType<PlayerController>();
            var wanted = WantedSystem.Instance;
            Assert.IsNotNull(session);
            Assert.IsNotNull(player);
            if (wanted != null) wanted.StartAtLevel(0);

            CarController car = player.Vehicle;
            Assert.IsNotNull(car, "开局玩家应在座驾内");
            Assert.AreEqual(car.MaxHealth, car.Health, 0.1f);

            // 扣至残血区间，触发车头冒烟特效
            car.ApplyDamage(car.MaxHealth * 0.72f);
            yield return null;
            Assert.IsFalse(car.IsWrecked);
            Assert.Less(car.Health / car.MaxHealth, 0.35f);

            // 致命伤害导致报废 WRECKED -> 自动紧急跳车且引擎锁死
            int prevWrecked = session.WreckedCount;
            car.ApplyDamage(car.MaxHealth);
            yield return null;
            yield return null;

            Assert.IsTrue(car.IsWrecked, "血量归零后未进入 IsWrecked 状态");
            Assert.Greater(session.WreckedCount, prevWrecked, "GameSessionManager 未记录报废事件");
            Assert.IsNull(player.Vehicle, "座驾报废后玩家未自动弃车逃生");

            car.SetInput(1f, 0.5f, false);
            Assert.AreEqual(0f, car.Throttle, 0.001f, "报废车辆不应再响应油门输入");
        }

        [UnityTest]
        public IEnumerator 警车近身围捕读条触发被捕并在安全屋复活()
        {
            var session = GameSessionManager.Instance;
            var player = Object.FindAnyObjectByType<PlayerController>();
            var wanted = WantedSystem.Instance;
            Assert.IsNotNull(session);
            Assert.IsNotNull(player);
            Assert.IsNotNull(wanted);
            Assert.GreaterOrEqual(session.Safehouses.Count, 3, "缺少 3 处天津地标安全屋");

            session.BustedDuration = 0.8f; // 加快测试验证耗时
            int cashBefore = session.Cash;
            wanted.StartAtLevel(2);

            CarController pCar = player.Vehicle;
            Assert.IsNotNull(pCar);
            pCar.SetInput(0f, 0f, true, true);

            // 在玩家车旁 5m 放置一辆执勤警车，模拟近身逼停围捕（禁用其巡航避免开走）
            Vector3 copPos = pCar.transform.position + pCar.transform.right * 4.5f + Vector3.up * 0.15f;
            var copCar = CarFactory.Create("TestArrestCop", wanted.PoliceRoot, Color.white, true, copPos, 0f);
            var copAi = copCar.gameObject.AddComponent<PoliceCarAI>();
            copAi.enabled = false;
            copCar.SetInput(0f, 0f, true, true);

            float wait = 0f;
            while (session.BustedCount == 0 && wait < 2.5f)
            {
                wait += Time.deltaTime;
                yield return null;
            }
            Assert.AreEqual(1, session.BustedCount, "警车近身低速围捕未触发 BUSTED");
            Assert.Less(session.Cash, cashBefore, "被捕后未扣除保释金");

            // 等待安全屋复活完成
            float waitRespawn = 0f;
            while (session.IsRespawning && waitRespawn < 2.5f)
            {
                waitRespawn += Time.deltaTime;
                yield return null;
            }
            Assert.IsFalse(session.IsRespawning, "安全屋复活流程超时未结束");
            Assert.AreEqual(0, wanted.Level, "被捕复活后通缉星级应清零");
            Assert.IsNotNull(player.Vehicle, "安全屋复活后玩家应重新坐进满血座驾");
            Assert.AreEqual(player.Vehicle.MaxHealth, player.Vehicle.Health, 0.1f);

            var nearestSh = session.GetNearestSafehouse(player.Vehicle.transform.position);
            Assert.IsNotNull(nearestSh);
            Assert.Less(Vector3.Distance(player.Vehicle.transform.position, nearestSh.Position), 12f,
                "被捕复活位置不在安全屋信标点");
        }

        [UnityTest]
        public IEnumerator 跨河任务触发封桥时3DGPS路线自动重算并完成领奖()
        {
            var mm = MissionManager.Instance;
            var session = GameSessionManager.Instance;
            var wanted = WantedSystem.Instance;
            var player = Object.FindAnyObjectByType<PlayerController>();
            Assert.IsNotNull(mm, "缺少 MissionManager");
            Assert.GreaterOrEqual(mm.Missions.Count, 3, "跨河任务数量不足 3 个");

            int cashBefore = session.Cash;
            mm.StartMission(0); // 解放桥突围 · 津湾急件
            yield return null;

            Assert.IsTrue(mm.IsMissionActive, "任务未能正常开启");
            Assert.GreaterOrEqual(wanted.Level, 2, "接取突围任务后未提升至 2 星通缉");
            Assert.Greater(mm.CurrentGpsPath.Count, 5, "3D A* GPS 导航路线未生成");

            // 等待 WantedSystem 封锁最近跨河大桥（解放桥），验证 GPS 路线自动重算且不含任何被封锁节点
            yield return new WaitForSeconds(0.5f);
            var g = GameBootstrap.Graph;
            Assert.GreaterOrEqual(wanted.BlockedBridgeIndex, 0, "2 星突围任务未触发大桥封锁");
            var blockedBridge = g.Bridges[wanted.BlockedBridgeIndex];

            Vector3 pPos = player.Vehicle.transform.position;
            mm.RefreshGpsRoute(pPos, mm.CurrentObjectivePos);
            Assert.Greater(mm.CurrentGpsPath.Count, 5, "封桥后 GPS 绕行路线断裂");

            foreach (int bn in blockedBridge.RoadblockNodeIds)
            {
                Vector3 blockedPos = g.Nodes[bn].Pos3D;
                for (int i = 1; i < mm.CurrentGpsPath.Count; i++)
                {
                    Assert.Greater(Vector3.Distance(mm.CurrentGpsPath[i], blockedPos), 0.5f,
                        "GPS 导航路线未绕开已被警方封锁的大桥节点");
                }
            }

            // 将玩家座驾送达望海楼终点光柱，验证任务结算与赏金发放
            player.Vehicle.Teleport(mm.CurrentObjectivePos + Vector3.up * 0.15f, 0f);
            yield return null;
            yield return null;

            Assert.IsFalse(mm.IsMissionActive, "抵达终点后任务未完成");
            Assert.AreEqual(1, mm.CompletedMissionCount);
            Assert.AreEqual(cashBefore + 3000, session.Cash, "完成跨河任务后未正确发放 ¥3000 赏金");
        }

        [UnityTest]
        public IEnumerator 海河昼夜切换联动九桥剪影与建筑万家灯火自发光()
        {
            Assert.IsNotNull(GameObject.Find("BridgeLandmark_金钢桥"), "缺少金钢桥彩虹红拱地标节点");
            Assert.IsNotNull(GameObject.Find("BridgeLandmark_大沽桥"), "缺少大沽桥日月双拱地标节点");
            Assert.IsNotNull(GameObject.Find("BridgeLandmark_解放桥"), "缺少解放桥百年钢桁架地标节点");
            Assert.IsNotNull(GameObject.Find("BridgeLandmark_赤峰桥"), "缺少赤峰桥斜塔斜拉索地标节点");

            var dnc = DayNightController.Instance;
            Assert.IsNotNull(dnc, "缺少 DayNightController");
            Assert.IsNotNull(dnc.SunLight, "昼夜系统未绑定主方向光");
            Assert.IsNotNull(dnc.BuildingMaterials, "昼夜系统未绑定建筑材质组");
            Assert.GreaterOrEqual(dnc.BuildingMaterials.Length, 6);

            dnc.SetTimeOfDay(15.0f);
            float daySunIntensity = dnc.SunLight.intensity;
            Color dayWindowEm = dnc.BuildingMaterials[3].GetColor("_EmissionColor");
            Assert.Less(dnc.NightFactor, 0.05f);
            Assert.Less(dayWindowEm.maxColorComponent, 0.05f, "白昼建筑窗户不应亮灯自发光");

            // 切换至 21:30 海河霓虹夜景
            dnc.SetTimeOfDay(21.5f);
            yield return null;
            yield return null;

            Assert.Greater(dnc.NightFactor, 0.90f);
            Assert.AreEqual("海河夜景", dnc.CurrentPhaseName);
            Assert.Less(dnc.SunLight.intensity, daySunIntensity * 0.5f, "海河夜景主光强度未降至月光档");

            Color nightWindowEm = dnc.BuildingMaterials[3].GetColor("_EmissionColor");
            Assert.Greater(nightWindowEm.maxColorComponent, 1.0f, "海河夜景下津塔/建筑万家灯火自发光未点亮");

            var player = Object.FindAnyObjectByType<PlayerController>();
            var sculptedBody = player.Vehicle.transform.Find("Visual/SculptedBody");
            Assert.IsNotNull(sculptedBody, "玩家座驾未升级为高精细雕塑车身 SculptedBody");
            Assert.AreEqual(VehicleMeshBuilder.BodySubmeshCount, sculptedBody.GetComponent<MeshFilter>().sharedMesh.subMeshCount,
                "雕塑车身应包含车漆/双拼/黑饰件/镀铬/高反光玻璃/车牌 6 套子网格");
            var wheel0 = player.Vehicle.transform.Find("Visual/Wheel0");
            Assert.IsNotNull(wheel0);
            Assert.AreEqual(3, wheel0.GetComponent<MeshFilter>().sharedMesh.subMeshCount,
                "车轮应包含橡胶胎/5辐合金轮毂/刹车卡钳 3 套子网格");

            var vfx = player.Vehicle.GetComponentInChildren<VehicleVFX>();
            Assert.IsNotNull(vfx, "玩家座驾未挂载 VehicleVFX");
            Assert.IsNotNull(vfx.PlayerSpotLight, "玩家座驾缺少夜间前大灯光束");
            Assert.IsTrue(vfx.PlayerSpotLight.enabled, "海河夜景下玩家前大灯未自动开启");

            // 恢复白昼
            dnc.SetTimeOfDay(15.0f);
        }

        [UnityTest]
        public IEnumerator 战术小地图与零资产程序化合成音效就绪()
        {
            var hud = GameHudUI.Instance;
            var minimap = MinimapSystem.Instance;
            var audioSys = ProceduralAudioSystem.Instance;

            Assert.IsNotNull(hud, "缺少 GameHudUI");
            Assert.IsNotNull(hud.HudCanvas, "uGUI HUD Canvas 未构建");
            Assert.IsNotNull(minimap, "缺少 MinimapSystem");
            Assert.IsNotNull(minimap.MapTexture, "未从 Resources 加载到 1024×1024 HaiheMinimap 底图");
            Assert.AreEqual(1024, minimap.MapTexture.width);

            Assert.IsNotNull(audioSys, "缺少 ProceduralAudioSystem");
            Assert.IsTrue(audioSys.IsInitialized, "程序化合成音效未完成初始化");
            Assert.IsNotNull(audioSys.EngineClip);
            Assert.IsNotNull(audioSys.DriftClip);
            Assert.IsNotNull(audioSys.SirenClip);

            var player = Object.FindAnyObjectByType<PlayerController>();
            var car = player.Vehicle;
            player.enabled = false;
            car.SetInput(0f, 0f, true);
            yield return new WaitForSeconds(0.3f);
            float idlePitch = audioSys.CurrentEnginePitch;

            car.SetInput(1f, 0f, false);
            yield return new WaitForSeconds(1.2f);
            Assert.Greater(audioSys.CurrentEnginePitch, idlePitch + 0.12f,
                "车辆加速后程序化引擎音高未随车速与油门攀升");
        }

        [UnityTest]
        public IEnumerator 车流反复生成回收不泄漏材质()
        {
            // 先预热一次全车型共享材质缓存
            for (int k = 0; k < 6; k++)
            {
                var warm = CarFactory.CreateArchetype("Warm_" + k, null, (VehicleKind)k, k, new Vector3(0f, 50f, 0f), 0f, k == 5);
                Object.Destroy(warm.gameObject);
            }
            yield return null;
            yield return null;

            int baselineMats = Resources.FindObjectsOfTypeAll<Material>().Length;

            for (int i = 0; i < 60; i++)
            {
                var kind = (VehicleKind)(i % 6);
                var c = CarFactory.CreateArchetype("LeakCheck_" + i, null, kind, i % 4,
                    new Vector3((i % 10) * 4f, 60f, (i / 10) * 4f), 0f, kind == VehicleKind.PoliceCruiser);
                Object.Destroy(c.gameObject);
                if (i % 15 == 14) yield return null;
            }
            yield return null;
            yield return null;

            int afterMats = Resources.FindObjectsOfTypeAll<Material>().Length;
            int delta = afterMats - baselineMats;
            Assert.LessOrEqual(delta, 5,
                $"反复生成并销毁 60 辆车后材质数量异常增长：{baselineMats} -> {afterMats} (+{delta})");
        }

        [UnityTest]
        public IEnumerator A星寻路二叉堆性能与连通正确性()
        {
            var wanted = WantedSystem.Instance;
            if (wanted != null) wanted.StartAtLevel(0);
            yield return null;

            var g = GameBootstrap.Graph;
            Assert.IsNotNull(g);
            Assert.Greater(g.Nodes.Count, 6000);

            var rng = new System.Random(20261215);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int validPaths = 0;
            const int Queries = 200;

            for (int q = 0; q < Queries; q++)
            {
                int from = rng.Next(g.Nodes.Count);
                int to = rng.Next(g.Nodes.Count);
                if (from == to || g.IsBlocked(from) || g.IsBlocked(to)) continue;

                var path = g.FindPath(from, to);
                if (path.Count == 0) continue;

                validPaths++;
                Assert.AreEqual(from, path[0], "路径起点不匹配");
                Assert.AreEqual(to, path[path.Count - 1], "路径终点不匹配");

                for (int i = 0; i < path.Count - 1; i++)
                {
                    int u = path[i];
                    int v = path[i + 1];
                    Assert.IsFalse(g.IsBlocked(v), "路径包含了被封锁节点");
                    Assert.IsTrue(g.Nodes[u].Neighbours.Contains(v), $"路径相邻节点 {u} -> {v} 之间不存在拓扑边");
                }
            }
            sw.Stop();

            Assert.Greater(validPaths, 180, $"200 次随机查询仅找到 {validPaths} 条连通路径");
            Assert.Less(sw.ElapsedMilliseconds, 2000L,
                $"8126 节点图执行 200 次 A* 寻路耗时过长：{sw.ElapsedMilliseconds} ms");
        }
    }
}

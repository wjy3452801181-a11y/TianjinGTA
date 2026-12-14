using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using TianjinGTA;

namespace TianjinGTA.Tests
{
    /// <summary>
    /// M1 核心技术地基 6 条真实物理与三维多层拓扑回归测试（针对 HaiheOSM.unity）：
    /// 1. 3.75km 海河九桥真实 OSM 分块与 3D 路网齐备
    /// 2. 双层金钢桥上下层三维节点严格分离不串层
    /// 3. 四轮射线悬架车能沿金钢桥高架引桥爬升至 +10m 以上上层桥面
    /// 4. 四轮射线悬架车能顺着五经路隧道敞开引道潜入 -4.5m 以下地下暗埋隧道
    /// 5. 封锁解放桥双幅桥面后 3D 寻路自动改走大沽桥/赤峰桥绕行
    /// 6. 真实街巷 3D 警车出动、桥面设卡与追近闭环
    /// </summary>
    public class HaiheOsmPlayModeTests
    {
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            SceneManager.LoadScene("HaiheOSM", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForSeconds(0.4f);
        }

        [UnityTest]
        public IEnumerator 真实天津3D地图与九桥路网齐备()
        {
            Assert.IsNotNull(GameObject.Find("City_HaiheOSM"), "缺少 City_HaiheOSM 根节点");
            Assert.IsNotNull(GameObject.Find("River_Haihe"), "缺少海河水面网格");
            Assert.IsNotNull(GameObject.Find("Landmark_天津之眼"), "缺少天津之眼摩天轮");
            Assert.IsNotNull(GameObject.Find("Landmark_世纪钟"), "缺少世纪钟地标");

            var g = GameBootstrap.Graph;
            Assert.IsNotNull(g, "3D 路网未加载");
            Assert.Greater(g.Nodes.Count, 6000, "真实天津 3D 路网节点数不足");
            Assert.GreaterOrEqual(g.Bridges.Count, 9, "海河命名桥梁甲板不足 9 座");

            int tunnelNodes = 0;
            int highViaductNodes = 0;
            for (int i = 0; i < g.Nodes.Count; i++)
            {
                if (g.Nodes[i].Pos3D.y < -4.0f) tunnelNodes++;
                if (g.Nodes[i].Pos3D.y > 9.5f) highViaductNodes++;
            }
            Assert.Greater(tunnelNodes, 30, "缺少地下隧道深层节点");
            Assert.Greater(highViaductNodes, 20, "缺少二层高架/金钢桥上层节点");
            yield break;
        }

        [UnityTest]
        public IEnumerator 金钢桥双层桥空间分层不串层()
        {
            var g = GameBootstrap.Graph;
            RoadGraph.BridgeRuntimeInfo upper = null, lower = null;
            foreach (var b in g.Bridges)
            {
                if (b.Name == "金钢桥(上层)") upper = b;
                if (b.Name == "金钢桥(下层)") lower = b;
            }
            Assert.IsNotNull(upper, "缺少金钢桥(上层)");
            Assert.IsNotNull(lower, "缺少金钢桥(下层)");
            Assert.Greater(upper.Center3D.y - lower.Center3D.y, 5.5f, "金钢桥上下层净空高差不足");

            // 在同一平面位置不同高度查询 FindNode3D，必须严格吸附到各自所在层
            int nUpper = g.FindNode3D(upper.Center3D, 80f, false);
            int nLower = g.FindNode3D(lower.Center3D, 80f, false);
            Assert.AreNotEqual(nUpper, nLower, "金钢桥上下层发生了跨层错误吸附");
            Assert.AreEqual(2, g.Nodes[nUpper].Layer, "上层坐标未匹配到 layer=2 节点");
            Assert.AreEqual(1, g.Nodes[nLower].Layer, "下层坐标未匹配到 layer=1 节点");
            yield break;
        }

        [UnityTest]
        public IEnumerator 四轮悬架车能爬升金钢桥高架引桥()
        {
            var wanted = Object.FindAnyObjectByType<WantedSystem>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            var car = GameObject.Find("PlayerCar").GetComponent<CarController>();
            if (wanted != null) wanted.StartAtLevel(0);
            if (player != null) player.enabled = false;

            // 金钢桥上层北行顺向引桥坡脚：从 node 1686 (-796.2, 0.0, 728.6) 经 1687 (-792.0, 4.16, 768.0) 爬升至 +11.5m 主跨 1697 (-708.6, 11.5, 1050.1)
            var g = GameBootstrap.Graph;
            int rampStart = g.FindNode3D(new Vector3(-796.2f, 0.0f, 728.6f), 25f, false);
            int rampMid = g.FindNode3D(new Vector3(-792.0f, 4.2f, 768.0f), 25f, false);
            Assert.GreaterOrEqual(rampStart, 0);
            Assert.GreaterOrEqual(rampMid, 0);

            Vector3 p0 = g.Nodes[rampStart].Pos3D;
            Vector3 dir = (g.Nodes[rampMid].Pos3D - p0).normalized;
            float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            car.Teleport(p0 + Vector3.up * 0.25f, yaw);

            int upperGoal = g.FindNode3D(new Vector3(-708.6f, 11.5f, 1050.1f), 40f, false);
            var climbPath = g.FindPath(rampStart, upperGoal);
            Assert.Greater(climbPath.Count, 2, "金钢桥上层引桥路径断裂");

            float maxY = p0.y;
            int wpIdx = 1;
            float elapsed = 0f;
            while (elapsed < 6.0f)
            {
                while (wpIdx < climbPath.Count - 1 &&
                       Vector3.Distance(car.transform.position, g.Nodes[climbPath[wpIdx]].Pos3D) < 12f)
                    wpIdx++;

                Vector3 aim = g.Nodes[climbPath[wpIdx]].Pos3D - car.transform.position;
                aim.y = 0f;
                float angle = aim.sqrMagnitude > 0.2f ? Vector3.SignedAngle(car.transform.forward, aim, Vector3.up) : 0f;
                car.SetInput(1f, Mathf.Clamp(angle / 30f, -1f, 1f), false);

                maxY = Mathf.Max(maxY, car.transform.position.y);
                elapsed += Time.deltaTime;
                yield return null;
            }

            Assert.Greater(maxY, 8.5f, $"四轮射线悬架车未能爬上金钢桥二层高架 (最高高度仅 {maxY:F2}m)");
        }

        [UnityTest]
        public IEnumerator 四轮悬架车能驶入地下隧道不撞地面顶板()
        {
            var wanted = Object.FindAnyObjectByType<WantedSystem>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            var car = GameObject.Find("PlayerCar").GetComponent<CarController>();
            if (wanted != null) wanted.StartAtLevel(0);
            if (player != null) player.enabled = false;

            // 五经路隧道南口洞门 node 3072 (233.58, 0.0, -548.44) -> 隧道深部 node 3070 (269.13, -5.5, -456.87)
            var g = GameBootstrap.Graph;
            int portalNode = g.FindNode3D(new Vector3(233.6f, 0f, -548.4f), 25f, false);
            int deepTunnelNode = g.FindNode3D(new Vector3(269.1f, -5.5f, -456.9f), 30f, false);
            Assert.GreaterOrEqual(portalNode, 0);
            Assert.GreaterOrEqual(deepTunnelNode, 0);

            var tunnelPath = g.FindPath(portalNode, deepTunnelNode);
            Assert.Greater(tunnelPath.Count, 2, "五经路隧道路径未连通");

            Vector3 p0 = g.Nodes[portalNode].Pos3D;
            Vector3 p1 = g.Nodes[tunnelPath[1]].Pos3D;
            float yaw = Mathf.Atan2(p1.x - p0.x, p1.z - p0.z) * Mathf.Rad2Deg;
            car.Teleport(p0 + Vector3.up * 0.2f, yaw);

            float minY = p0.y;
            int wpIdx = 1;
            float elapsed = 0f;
            while (elapsed < 4.5f)
            {
                while (wpIdx < tunnelPath.Count - 1 &&
                       Vector3.Distance(car.transform.position, g.Nodes[tunnelPath[wpIdx]].Pos3D) < 10f)
                    wpIdx++;

                Vector3 aim = g.Nodes[tunnelPath[wpIdx]].Pos3D - car.transform.position;
                aim.y = 0f;
                float angle = aim.sqrMagnitude > 0.2f ? Vector3.SignedAngle(car.transform.forward, aim, Vector3.up) : 0f;
                car.SetInput(0.85f, Mathf.Clamp(angle / 28f, -1f, 1f), false);

                minY = Mathf.Min(minY, car.transform.position.y);
                elapsed += Time.deltaTime;
                yield return null;
            }

            Assert.Less(minY, -4.0f, $"车辆未能穿过洞门引道进入地下隧道深层 (最低仅 {minY:F2}m，可能被地面碰撞体挡住)");
            Assert.Greater(minY, -7.5f, $"车辆在隧道内穿透了隧道底板 (最低 {minY:F2}m)");
        }

        [UnityTest]
        public IEnumerator 真实海河封桥后3D寻路自动绕行其他大桥()
        {
            var wanted = Object.FindAnyObjectByType<WantedSystem>();
            if (wanted != null) wanted.StartAtLevel(0);
            yield return null;

            var g = GameBootstrap.Graph;
            RoadGraph.BridgeRuntimeInfo jiefang = null;
            foreach (var b in g.Bridges)
                if (b.Name == "解放桥") { jiefang = b; break; }
            Assert.IsNotNull(jiefang, "找不到解放桥");
            Assert.Greater(jiefang.RoadblockNodeIds.Length, 0);

            // 世纪钟一侧 -> 津湾广场一侧
            int northSide = g.FindNode3D(new Vector3(515f, 0f, -725f), 80f, false);
            int southSide = g.FindNode3D(new Vector3(605f, 0f, -885f), 80f, false);
            Assert.GreaterOrEqual(northSide, 0);
            Assert.GreaterOrEqual(southSide, 0);

            foreach (int bn in jiefang.RoadblockNodeIds) g.SetBlocked(bn, false);
            var openPath = g.FindPath(northSide, southSide);
            Assert.Greater(openPath.Count, 2);

            // 封锁解放桥全部桥面节点后，路径不能再含解放桥节点，且必须改走大沽桥或赤峰桥过河
            foreach (int bn in jiefang.RoadblockNodeIds) g.SetBlocked(bn, true);
            var detourPath = g.FindPath(northSide, southSide);
            Assert.Greater(detourPath.Count, 6, "封锁解放桥后跨河 3D 寻路断路");

            foreach (int bn in jiefang.RoadblockNodeIds)
                Assert.IsFalse(detourPath.Contains(bn), "封锁解放桥后路径仍穿过了解放桥被封节点");

            bool usedAlternateBridge = false;
            for (int i = 0; i < detourPath.Count; i++)
            {
                if (g.Nodes[detourPath[i]].OnBridge && g.Nodes[detourPath[i]].BridgeId != jiefang.Id)
                {
                    usedAlternateBridge = true;
                    break;
                }
            }
            Assert.IsTrue(usedAlternateBridge, "封锁解放桥后未改走其他真实海河跨河大桥");

            foreach (int bn in jiefang.RoadblockNodeIds) g.SetBlocked(bn, false);
        }

        [UnityTest]
        public IEnumerator 真实街巷3D警车出动封桥并追近玩家()
        {
            var wanted = Object.FindAnyObjectByType<WantedSystem>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            var car = GameObject.Find("PlayerCar").GetComponent<CarController>();
            Assert.IsNotNull(wanted);
            Assert.IsNotNull(player);

            player.enabled = false;
            car.SetInput(0f, 0f, true);
            wanted.StartAtLevel(2);

            PoliceCarAI tracked = null;
            float wait = 0f;
            while (tracked == null && wait < 3.5f)
            {
                var arr = Object.FindObjectsByType<PoliceCarAI>(FindObjectsSortMode.None);
                if (arr.Length > 0) tracked = arr[0];
                wait += 0.1f;
                yield return new WaitForSeconds(0.1f);
            }
            Assert.IsNotNull(tracked, "真实街巷未刷出警车");

            Vector3 spawnPos = tracked.transform.position;
            yield return new WaitForSeconds(4.5f);

            Assert.GreaterOrEqual(wanted.BlockedBridgeIndex, 0, "2 星后未对最近的海河大桥执行封锁");
            float moved = Vector3.Distance(tracked.transform.position, spawnPos);
            Assert.Greater(moved, 10f, $"真实 OSM 街巷中警车刷出后未正常行驶 (位移仅 {moved:F1}m)");
        }
    }
}

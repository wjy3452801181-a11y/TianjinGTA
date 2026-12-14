using UnityEngine;
using System.Collections.Generic;

namespace TianjinGTA
{
    /// <summary>
    /// 通缉系统（3 星制）：按热度调度 3D 路网警车，并在 2 星及以上对最近跨河大桥生成双车路障并封锁桥面节点。
    /// </summary>
    public class WantedSystem : MonoBehaviour
    {
        public static WantedSystem Instance { get; private set; }

        [Header("引用")]
        public Transform PlayerTarget;
        public RoadGraph Graph;
        public Transform PoliceRoot;
        public Transform BlockadeRoot;

        [Header("数值")]
        public int Level { get; private set; }
        public float Heat;
        public float HeatDecayPerSecond = 1.2f;
        public float[] LevelHeat = { 0f, 12f, 45f, 95f };

        [Header("警力")]
        public int[] PoliceCountByLevel = { 0, 2, 4, 6 };
        public float SpawnDistanceMin = 70f;
        public float SpawnDistanceMax = 240f;

        private readonly List<PoliceCarAI> _police = new List<PoliceCarAI>();
        private readonly List<CarController> _blockadeCars = new List<CarController>();
        private readonly List<int> _blockedNodes = new List<int>();
        private float _spawnTimer;
        private float _blockadeTimer;
        private int _blockedBridgeIndex = -1;

        public int BlockedBridgeIndex => _blockedBridgeIndex;
        public string BlockedBridgeName
        {
            get
            {
                if (_blockedBridgeIndex < 0) return null;
                if (Graph != null && _blockedBridgeIndex < Graph.Bridges.Count)
                    return Graph.Bridges[_blockedBridgeIndex].Name;
                return null;
            }
        }

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void ReportCrime(float heat, Vector3 position)
        {
            Heat = Mathf.Clamp(Heat + heat, 0f, 130f);
            UpdateLevel();
        }

        public void StartAtLevel(int level)
        {
            level = Mathf.Clamp(level, 0, LevelHeat.Length - 1);
            Heat = level == 0 ? 0f : Mathf.Min(LevelHeat[level] + 12f, 129f);
            Level = level;
            if (level >= 2)
            {
                _blockadeTimer = 0f;
            }
            else if (_blockedBridgeIndex >= 0)
            {
                ClearBlockade();
            }
        }

        private void UpdateLevel()
        {
            int newLevel = 0;
            for (int i = 1; i < LevelHeat.Length; i++)
                if (Heat >= LevelHeat[i]) newLevel = i;

            if (newLevel > Level)
            {
                Level = newLevel;
                if (Level >= 2) _blockadeTimer = 0f;
            }
            else if (newLevel < Level)
            {
                Level = newLevel;
                if (Level < 2 && _blockedBridgeIndex >= 0) ClearBlockade();
            }
        }

        private void Update()
        {
            if (PlayerTarget == null) return;

            bool seen = false;
            for (int i = 0; i < _police.Count; i++)
            {
                if (_police[i] == null) continue;
                if (Vector3.Distance(_police[i].transform.position, PlayerTarget.position) < 80f)
                {
                    seen = true;
                    break;
                }
            }
            if (!seen && Heat > 0f)
            {
                float decay = HeatDecayPerSecond / (1f + Level * 0.45f);
                Heat = Mathf.Max(0f, Heat - decay * Time.deltaTime);
                UpdateLevel();
            }

            ManagePolice();
            ManageBlockade();
        }

        // ── 警力调度 ─────────────────────────────────────────────
        private void ManagePolice()
        {
            int want = PoliceCountByLevel[Mathf.Clamp(Level, 0, PoliceCountByLevel.Length - 1)];

            for (int i = _police.Count - 1; i >= 0; i--)
            {
                if (_police[i] == null) { _police.RemoveAt(i); continue; }
                if (Level == 0 && Vector3.Distance(_police[i].transform.position, PlayerTarget.position) > 260f)
                {
                    Destroy(_police[i].gameObject);
                    _police.RemoveAt(i);
                }
            }

            _spawnTimer -= Time.deltaTime;
            if (_police.Count < want && _spawnTimer <= 0f)
            {
                _spawnTimer = 1.4f;
                SpawnPolice();
            }
        }

        private bool IsNearExistingUnit(Vector3 pos, float minSpacing)
        {
            float minSq = minSpacing * minSpacing;
            for (int i = 0; i < _police.Count; i++)
            {
                if (_police[i] == null) continue;
                if ((_police[i].transform.position - pos).sqrMagnitude < minSq) return true;
            }
            for (int i = 0; i < _blockadeCars.Count; i++)
            {
                if (_blockadeCars[i] == null) continue;
                if ((_blockadeCars[i].transform.position - pos).sqrMagnitude < minSq) return true;
            }
            return false;
        }

        private void SpawnPolice()
        {
            if (Graph == null || Graph.Nodes.Count == 0 || PlayerTarget == null) return;

            Vector3 playerPos = PlayerTarget.position;
            Vector2 playerFlat = new Vector2(playerPos.x, playerPos.z);
            int best = -1;
            float bestD = float.MaxValue;

            for (int id = 0; id < Graph.Nodes.Count; id++)
            {
                var nd = Graph.Nodes[id];
                if (Graph.IsBlocked(id) || nd.OnBridge || nd.InTunnel) continue;
                float d = Vector2.Distance(nd.Pos, playerFlat);
                if (d < SpawnDistanceMin || d > SpawnDistanceMax) continue;
                if (IsNearExistingUnit(nd.Pos3D, 22f)) continue;
                if (d < bestD) { bestD = d; best = id; }
            }
            if (best < 0) { Debug.LogWarning("[Wanted] 附近无可用空闲路网节点，暂缓出警"); return; }

            Vector3 p3 = Graph.Nodes[best].Pos3D;
            float spawnYaw = ComputeRoadAlignedYaw(best, playerFlat);

            var car = CarFactory.Create("PoliceCar", PoliceRoot, Color.white, true,
                new Vector3(p3.x, p3.y + 0.12f, p3.z), spawnYaw);
            var ai = car.gameObject.AddComponent<PoliceCarAI>();
            ai.Graph = Graph;
            ai.Target = PlayerTarget;
            ai.Wanted = this;
            ai.NotifyDispatch(playerPos);
            _police.Add(ai);
            Debug.Log($"[Wanted] 警车出动 @ ({p3.x:F1}, {p3.y:F1}, {p3.z:F1})  当前警力 {_police.Count}");
        }

        private float ComputeRoadAlignedYaw(int nodeId, Vector2 targetFlat)
        {
            var node = Graph.Nodes[nodeId];
            if (node.Neighbours.Count == 0)
            {
                Vector2 toPlayer = (targetFlat - node.Pos).normalized;
                return Mathf.Atan2(toPlayer.x, toPlayer.y) * Mathf.Rad2Deg;
            }

            int bestNb = node.Neighbours[0];
            float bestDist = float.MaxValue;
            for (int i = 0; i < node.Neighbours.Count; i++)
            {
                int nb = node.Neighbours[i];
                float d = (Graph.Nodes[nb].Pos - targetFlat).sqrMagnitude;
                if (d < bestDist) { bestDist = d; bestNb = nb; }
            }
            Vector2 roadDir = (Graph.Nodes[bestNb].Pos - node.Pos).normalized;
            return Mathf.Atan2(roadDir.x, roadDir.y) * Mathf.Rad2Deg;
        }

        // ── 3D 跨河桥梁路障（支持双幅桥面与双层金钢桥分层封锁）────
        private void ManageBlockade()
        {
            if (Level < 2)
            {
                if (_blockedBridgeIndex >= 0) ClearBlockade();
                return;
            }
            if (Graph == null || Graph.Bridges.Count == 0) return;

            _blockadeTimer -= Time.deltaTime;
            if (_blockadeTimer > 0f) return;

            int pick = -1;
            float bestScore = float.MaxValue;
            float actualDist = float.MaxValue;
            Vector3 pPos = PlayerTarget.position;
            Vector2 pp = new Vector2(pPos.x, pPos.z);

            for (int i = 0; i < Graph.Bridges.Count; i++)
            {
                var b = Graph.Bridges[i];
                float d = Vector2.Distance(new Vector2(b.Center3D.x, b.Center3D.z), pp);
                float vertPenalty = Mathf.Abs(b.Center3D.y - pPos.y) * 2.5f;
                float score = (b.GoodForRoadblock ? d : d + 180f) + vertPenalty;
                if (score < bestScore)
                {
                    bestScore = score;
                    actualDist = d;
                    pick = i;
                }
            }
            if (pick < 0 || actualDist > 750f)
            {
                _blockadeTimer = 2.5f;
                return;
            }

            bool hasLiveBlockade = false;
            for (int i = 0; i < _blockadeCars.Count; i++)
                if (_blockadeCars[i] != null) { hasLiveBlockade = true; break; }

            if (pick == _blockedBridgeIndex && hasLiveBlockade)
            {
                _blockadeTimer = 4f;
                return;
            }

            ClearBlockade();
            _blockedBridgeIndex = pick;
            _blockadeTimer = 6f;
            var br = Graph.Bridges[pick];

            Vector2 flow = br.FlowDir.sqrMagnitude > 1e-4f ? br.FlowDir.normalized : Vector2.right;
            float baseYaw = Mathf.Atan2(flow.x, flow.y) * Mathf.Rad2Deg;
            float lateralSpread = Mathf.Clamp(br.Width * 0.24f, 3.2f, 5.2f);

            for (int s = -1; s <= 1; s += 2)
            {
                Vector2 carFlat = new Vector2(br.Center3D.x, br.Center3D.z) + flow * (s * lateralSpread);
                float yaw = s < 0 ? baseYaw + 12f : baseYaw + 168f;
                var car = CarFactory.Create("Blockade_" + br.Name, BlockadeRoot, Color.white, true,
                    new Vector3(carFlat.x, br.Center3D.y + 0.22f, carFlat.y), yaw);
                car.SetInput(0f, 0f, true, true);
                _blockadeCars.Add(car);
            }

            if (br.RoadblockNodeIds != null && br.RoadblockNodeIds.Length > 0)
            {
                for (int i = 0; i < br.RoadblockNodeIds.Length; i++)
                {
                    int nid = br.RoadblockNodeIds[i];
                    _blockedNodes.Add(nid);
                    Graph.SetBlocked(nid, true);
                }
            }
            else
            {
                int fallbackNode = Graph.FindNode3D(br.Center3D, 45f, false);
                if (fallbackNode >= 0)
                {
                    _blockedNodes.Add(fallbackNode);
                    Graph.SetBlocked(fallbackNode, true);
                }
            }
        }

        private void ClearBlockade()
        {
            for (int i = 0; i < _blockadeCars.Count; i++)
                if (_blockadeCars[i] != null) Destroy(_blockadeCars[i].gameObject);
            _blockadeCars.Clear();

            for (int i = 0; i < _blockedNodes.Count; i++)
                if (Graph != null) Graph.SetBlocked(_blockedNodes[i], false);
            _blockedNodes.Clear();
            _blockedBridgeIndex = -1;
        }

        public bool IsBlockedBridge(int bridgeIndex) => bridgeIndex == _blockedBridgeIndex;
    }
}

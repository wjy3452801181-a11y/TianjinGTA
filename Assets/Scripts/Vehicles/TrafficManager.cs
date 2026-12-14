using System.Collections.Generic;
using UnityEngine;

namespace TianjinGTA
{
    /// <summary>
    /// 津门动态社会车流调度器：
    /// 在玩家周围 [68m, 340m] 环形视距内流式生成与回收 ~26 辆天津特色市民车辆
    /// （津门出租车、新能源网约车、城市 SUV、货运面包车），支持玩家 F 键当街拦车接管。
    /// </summary>
    public class TrafficManager : MonoBehaviour
    {
        public static TrafficManager Instance { get; private set; }

        public RoadGraph Graph;
        public Transform PlayerTarget;
        public Transform TrafficRoot;

        public int TargetVehicleCount = 26;
        public float MinSpawnDist = 68f;
        public float MaxSpawnDist = 340f;
        public float DespawnDist = 420f;

        private readonly List<TrafficCarAI> _active = new List<TrafficCarAI>();
        private float _spawnTickTimer;
        private int _serialCounter;

        public IReadOnlyList<TrafficCarAI> ActiveTraffic => _active;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void Start()
        {
            if (TrafficRoot == null)
            {
                var t = transform.Find("Traffic");
                if (t == null)
                {
                    t = new GameObject("Traffic").transform;
                    t.SetParent(transform, false);
                }
                TrafficRoot = t;
            }

            if (Graph != null && PlayerTarget != null)
            {
                int initialBatch = Mathf.Min(14, TargetVehicleCount);
                for (int i = 0; i < initialBatch; i++)
                    SpawnTrafficUnit(PlayerTarget.position, MinSpawnDist, MaxSpawnDist);
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (Graph == null || PlayerTarget == null) return;

            Vector3 pPos = PlayerTarget.position;
            float despawnSq = DespawnDist * DespawnDist;

            for (int i = _active.Count - 1; i >= 0; i--)
            {
                var unit = _active[i];
                if (unit == null)
                {
                    _active.RemoveAt(i);
                    continue;
                }
                float distSq = (unit.transform.position - pPos).sqrMagnitude;
                bool stuckOutOfSight = unit.StuckTimer > 7.5f && distSq > 75f * 75f;
                if (distSq > despawnSq || stuckOutOfSight)
                {
                    Destroy(unit.gameObject);
                    _active.RemoveAt(i);
                }
            }

            _spawnTickTimer -= Time.deltaTime;
            if (_active.Count < TargetVehicleCount && _spawnTickTimer <= 0f)
            {
                _spawnTickTimer = 0.28f;
                SpawnTrafficUnit(pPos, MinSpawnDist, MaxSpawnDist);
            }
        }

        /// <summary>玩家按 F 抢车时将社会车辆移交给玩家控制，不再纳入远处自动回收池。</summary>
        public void ReleaseToPlayer(CarController car)
        {
            if (car == null) return;
            var ai = car.GetComponent<TrafficCarAI>();
            if (ai != null)
            {
                _active.Remove(ai);
                Destroy(ai);
            }
            car.transform.SetParent(null, true);
            var spec = VehicleSpec.Get(car.Archetype);
            car.MaxSpeed = spec.MaxSpeed;
        }

        public TrafficCarAI SpawnTrafficUnit(Vector3 centerPos, float minDist, float maxDist)
        {
            if (Graph == null || Graph.Nodes.Count == 0) return null;

            Vector2 centerFlat = new Vector2(centerPos.x, centerPos.z);
            int pickedNode = -1;
            int pickedNext = -1;

            for (int attempt = 0; attempt < 45; attempt++)
            {
                int cand = Random.Range(0, Graph.Nodes.Count);
                var nd = Graph.Nodes[cand];
                if (nd.InTunnel || Graph.IsBlocked(cand) || nd.Links.Count == 0) continue;

                float d = Vector2.Distance(nd.Pos, centerFlat);
                if (d < minDist || d > maxDist) continue;
                if (IsTooCloseToOtherCar(nd.Pos3D, 18f)) continue;

                // 寻找顺向邻居（CostScale <= 1.08f）
                int bestNext = -1;
                for (int k = 0; k < nd.Links.Count; k++)
                {
                    var lk = nd.Links[k];
                    if (lk.CostScale <= 1.08f && !Graph.IsBlocked(lk.To))
                    {
                        bestNext = lk.To;
                        break;
                    }
                }
                if (bestNext < 0) continue;

                pickedNode = cand;
                pickedNext = bestNext;
                break;
            }

            if (pickedNode < 0 || pickedNext < 0) return null;

            Vector3 pA = Graph.Nodes[pickedNode].Pos3D;
            Vector3 pB = Graph.Nodes[pickedNext].Pos3D;
            Vector3 dir = pB - pA;
            if (dir.sqrMagnitude < 0.05f) return null;
            float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;

            VehicleKind kind = RollTianjinArchetype();
            int variant = Random.Range(0, 6);
            _serialCounter++;

            var car = CarFactory.CreateArchetype(
                $"Traffic_{kind}_{_serialCounter}",
                TrafficRoot,
                kind,
                variant,
                pA + Vector3.up * 0.14f,
                yaw);

            var ai = car.gameObject.AddComponent<TrafficCarAI>();
            ai.CruiseSpeed = Random.Range(12.5f, 18.0f);
            ai.SetupRoute(Graph, pickedNode, pickedNext);
            _active.Add(ai);
            return ai;
        }

        private bool IsTooCloseToOtherCar(Vector3 pos, float minSpacing)
        {
            float minSq = minSpacing * minSpacing;
            for (int i = 0; i < _active.Count; i++)
            {
                if (_active[i] == null) continue;
                if ((_active[i].transform.position - pos).sqrMagnitude < minSq) return true;
            }
            if (PlayerTarget != null && (PlayerTarget.position - pos).sqrMagnitude < minSq)
                return true;
            return false;
        }

        private static VehicleKind RollTianjinArchetype()
        {
            float r = Random.value;
            if (r < 0.36f) return VehicleKind.TianjinTaxi;
            if (r < 0.62f) return VehicleKind.RideShareEV;
            if (r < 0.82f) return VehicleKind.UrbanSUV;
            return VehicleKind.CityVan;
        }
    }
}

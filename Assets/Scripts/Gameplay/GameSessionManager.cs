using System.Collections.Generic;
using UnityEngine;

namespace TianjinGTA
{
    public class SafehousePoint
    {
        public string Name;
        public Vector3 Position;
        public int NodeId;
        public float ApproachYaw;
        public GameObject VisualRoot;
    }

    /// <summary>
    /// 核心沙盒循环管理器：
    /// 1) 玩家现金账户 (¥)
    /// 2) 3 处天津地标安全屋（津湾广场、意式风情区、古文化街）：驶入自动修车 & 非近身追击下消星
    /// 3) 警方近身低速围捕读条 (BUSTED) -> 扣保释金并在最近安全屋满血复活发车
    /// 4) 车辆耐久归零报废 (WRECKED) -> 自动紧急跳车逃生提示抢夺街车
    /// </summary>
    public class GameSessionManager : MonoBehaviour
    {
        public static GameSessionManager Instance { get; private set; }

        public RoadGraph Graph;
        public PlayerController Player;
        public WantedSystem Wanted;
        public CarController PrimaryPlayerCar;

        public int Cash { get; private set; } = 1500;
        public float BustedProgress { get; private set; }
        public int BustedCount { get; private set; }
        public int WreckedCount { get; private set; }
        public bool IsRespawning { get; private set; }

        public float BustedDuration = 3.2f;
        public float BustedRadius = 14.0f;

        private readonly List<SafehousePoint> _safehouses = new List<SafehousePoint>();
        private float _safehouseCooldown;
        private float _respawnTimer;
        private CarController _watchedCar;
        private Transform _beaconsRoot;
        private static Material s_safehousePadMat;

        public IReadOnlyList<SafehousePoint> Safehouses => _safehouses;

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
            if (Graph == null) Graph = GameBootstrap.Graph;
            if (Player == null) Player = PlayerController.Instance;
            if (Wanted == null) Wanted = WantedSystem.Instance;

            BuildSafehouses();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void AddCash(int amount)
        {
            Cash = Mathf.Max(0, Cash + amount);
        }

        private void BuildSafehouses()
        {
            _safehouses.Clear();
            if (Graph == null || Graph.Nodes.Count == 0) return;

            _beaconsRoot = new GameObject("SafehouseBeacons").transform;
            _beaconsRoot.SetParent(transform, false);

            // 3 处天津核心街区安全屋（距离开局出生点 50m 以上，避免开局首帧误触发）
            RegisterSafehouse("津湾广场安全屋", new Vector3(640f, 0f, -935f));
            RegisterSafehouse("意式风情区安全屋", new Vector3(-225f, 0f, -520f));
            RegisterSafehouse("古文化街安全屋", new Vector3(-615f, 0f, 420f));
        }

        private void RegisterSafehouse(string title, Vector3 desiredPos)
        {
            int nodeId = FindGroundRoadNode(desiredPos, 280f);
            Vector3 pos = nodeId >= 0 ? Graph.Nodes[nodeId].Pos3D : desiredPos;
            float yaw = 0f;
            if (nodeId >= 0 && Graph.Nodes[nodeId].Neighbours.Count > 0)
            {
                int nb = Graph.Nodes[nodeId].Neighbours[0];
                Vector3 d = Graph.Nodes[nb].Pos3D - pos;
                if (d.sqrMagnitude > 0.1f) yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            }

            var root = new GameObject("Safehouse_" + title);
            root.transform.SetParent(_beaconsRoot, false);
            root.transform.position = pos;

            if (s_safehousePadMat == null)
            {
                s_safehousePadMat = MaterialHelper.CreateLitMaterial("SafehousePad",
                    new Color(0.10f, 0.88f, 0.48f, 1f), 0.6f, true, new Color(0.20f, 1.65f, 0.85f));
            }
            var padMat = s_safehousePadMat;

            var pad = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pad.name = "BeaconPad";
            pad.transform.SetParent(root.transform, false);
            pad.transform.localPosition = new Vector3(0f, 0.08f, 0f);
            pad.transform.localScale = new Vector3(9.5f, 0.06f, 9.5f);
            pad.GetComponent<MeshRenderer>().sharedMaterial = padMat;
            pad.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Destroy(pad.GetComponent<Collider>());

            var pillar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pillar.name = "BeaconPillar";
            pillar.transform.SetParent(root.transform, false);
            pillar.transform.localPosition = new Vector3(0f, 5.5f, 0f);
            pillar.transform.localScale = new Vector3(0.55f, 5.5f, 0.55f);
            pillar.GetComponent<MeshRenderer>().sharedMaterial = padMat;
            pillar.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Destroy(pillar.GetComponent<Collider>());

            _safehouses.Add(new SafehousePoint
            {
                Name = title,
                Position = pos,
                NodeId = nodeId,
                ApproachYaw = yaw,
                VisualRoot = root
            });
        }

        private int FindGroundRoadNode(Vector3 desired, float radius)
        {
            int best = -1;
            float bestSq = radius * radius;
            for (int i = 0; i < Graph.Nodes.Count; i++)
            {
                var nd = Graph.Nodes[i];
                if (nd.OnBridge || nd.InTunnel || Mathf.Abs(nd.Pos3D.y) > 1.5f) continue;
                float sq = (nd.Pos3D - desired).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = i; }
            }
            return best >= 0 ? best : Graph.FindNode3D(desired, radius, false);
        }

        private void Update()
        {
            if (Player == null) Player = PlayerController.Instance;
            if (Wanted == null) Wanted = WantedSystem.Instance;
            if (Player == null) return;

            if (_safehouseCooldown > 0f) _safehouseCooldown -= Time.deltaTime;

            if (IsRespawning)
            {
                _respawnTimer -= Time.deltaTime;
                if (_respawnTimer <= 0f)
                    CompleteSafehouseRespawn();
                return;
            }

            WatchPlayerVehicleWreckState();
            CheckSafehouseTrigger();

            // 仅在玩家控制器处于激活态时累计被捕读条，确保接管控制的自动化物理测试不被意外传送打断
            if (Player.enabled)
                UpdateBustedCheck(Time.deltaTime);
            else
                BustedProgress = 0f;
        }

        private void WatchPlayerVehicleWreckState()
        {
            CarController cur = Player.Vehicle;
            if (cur != _watchedCar)
            {
                if (_watchedCar != null) _watchedCar.OnWrecked -= HandlePlayerCarWrecked;
                _watchedCar = cur;
                if (_watchedCar != null) _watchedCar.OnWrecked += HandlePlayerCarWrecked;
            }

            if (cur != null && cur.IsWrecked)
                HandlePlayerCarWrecked(cur);
        }

        private void HandlePlayerCarWrecked(CarController wreckedCar)
        {
            if (wreckedCar == null) return;
            wreckedCar.OnWrecked -= HandlePlayerCarWrecked;
            if (Player != null && Player.Vehicle == wreckedCar)
                Player.ExitVehicle();

            WreckedCount++;
            _watchedCar = null;
            GameHudUI.Instance?.ShowBanner(
                "座驾损毁报废 WRECKED",
                "已紧急弃车！按 [F] 抢夺路过天津街车，或前往绿色安全屋整备",
                new Color(1.0f, 0.36f, 0.16f), 4.0f);
        }

        private void CheckSafehouseTrigger()
        {
            if (_safehouseCooldown > 0f || _safehouses.Count == 0) return;

            Vector3 pPos = Player.Vehicle != null ? Player.Vehicle.transform.position : Player.transform.position;
            for (int i = 0; i < _safehouses.Count; i++)
            {
                var sh = _safehouses[i];
                if ((pPos - sh.Position).sqrMagnitude > 8.5f * 8.5f) continue;

                CarController car = Player.Vehicle;
                bool needRepair = car != null && car.Health < car.MaxHealth - 1f;
                bool hasWanted = Wanted != null && Wanted.Level > 0;
                if (!needRepair && !hasWanted) return;

                _safehouseCooldown = 8.0f;
                if (car != null) car.RepairFull();

                bool policeRightOnTail = IsPoliceWithin(pPos, 30f);
                if (hasWanted && !policeRightOnTail)
                {
                    Wanted.StartAtLevel(0);
                    ProceduralAudioSystem.Instance?.PlayChime(AudioChimeKind.SafehouseHeal);
                    GameHudUI.Instance?.ShowBanner(
                        sh.Name,
                        "车辆已满血修复 · 警方失去踪迹，通缉星级已清零",
                        new Color(0.18f, 0.92f, 0.54f), 3.0f);
                }
                else
                {
                    ProceduralAudioSystem.Instance?.PlayChime(AudioChimeKind.SafehouseHeal);
                    string sub = hasWanted ? "车辆已紧急修复（30m 内仍有追兵，甩开后可消星）" : "车辆耐久已完全修复";
                    GameHudUI.Instance?.ShowBanner(sh.Name, sub, new Color(0.18f, 0.92f, 0.54f), 2.6f);
                }
                break;
            }
        }

        public void UpdateBustedCheck(float dt)
        {
            if (Wanted == null || Wanted.Level <= 0 || Player == null)
            {
                BustedProgress = Mathf.MoveTowards(BustedProgress, 0f, dt * 0.8f);
                return;
            }

            Vector3 pPos = Player.Vehicle != null ? Player.Vehicle.transform.position : Player.transform.position;
            float speedKmh = Player.Vehicle != null ? Player.Vehicle.SpeedKmh : 0f;

            bool pinnedByPolice = speedKmh < 9.5f && IsPoliceWithin(pPos, BustedRadius);
            if (pinnedByPolice)
            {
                BustedProgress += dt / Mathf.Max(0.5f, BustedDuration);
                if (BustedProgress >= 1f)
                {
                    BustedProgress = 1f;
                    TriggerBusted();
                }
            }
            else
            {
                BustedProgress = Mathf.MoveTowards(BustedProgress, 0f, dt * 0.55f);
            }
        }

        private static bool IsPoliceWithin(Vector3 pos, float radius)
        {
            float rSq = radius * radius;
            var units = PoliceCarAI.Active;
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i] == null) continue;
                Vector3 up = units[i].transform.position;
                if (Mathf.Abs(up.y - pos.y) > 4.0f) continue;
                if ((up - pos).sqrMagnitude <= rSq) return true;
            }
            return false;
        }

        public void TriggerBusted()
        {
            if (IsRespawning) return;
            IsRespawning = true;
            _respawnTimer = 1.15f;
            BustedCount++;
            BustedProgress = 0f;

            int fine = Mathf.Min(Cash, 300);
            Cash -= fine;

            MissionManager.Instance?.FailCurrentMission("被天津警方围捕归案");
            ProceduralAudioSystem.Instance?.PlayChime(AudioChimeKind.Busted);
            GameHudUI.Instance?.ShowBanner(
                "被捕归案 BUSTED",
                $"缴纳保释金 -¥{fine} · 正在最近安全屋重新发车…",
                new Color(0.95f, 0.20f, 0.24f), 3.2f);
        }

        public void CompleteSafehouseRespawn()
        {
            IsRespawning = false;
            BustedProgress = 0f;
            _safehouseCooldown = 4.0f;

            if (Wanted != null)
            {
                Wanted.StartAtLevel(0);
                for (int i = PoliceCarAI.Active.Count - 1; i >= 0; i--)
                {
                    if (PoliceCarAI.Active[i] != null)
                        Destroy(PoliceCarAI.Active[i].gameObject);
                }
            }

            Vector3 pPos = Player != null ? Player.transform.position : Vector3.zero;
            SafehousePoint nearest = GetNearestSafehouse(pPos);
            Vector3 spawnPos = nearest != null ? nearest.Position + Vector3.up * 0.15f : pPos + Vector3.up * 0.2f;
            float spawnYaw = nearest != null ? nearest.ApproachYaw : 0f;

            if (Player != null)
            {
                CarController car = Player.Vehicle;
                if (car == null || car.IsWrecked)
                {
                    car = PrimaryPlayerCar;
                    if (car == null || car.IsWrecked)
                    {
                        car = CarFactory.CreateArchetype("PlayerCar_Respawn", null, VehicleKind.PlayerSport, 0, spawnPos, spawnYaw);
                        PrimaryPlayerCar = car;
                    }
                }
                car.RepairFull();
                car.Teleport(spawnPos, spawnYaw);
                if (Player.Vehicle != car)
                    Player.EnterVehicle(car);
            }
        }

        public SafehousePoint GetNearestSafehouse(Vector3 fromPos)
        {
            SafehousePoint best = null;
            float bestSq = float.MaxValue;
            for (int i = 0; i < _safehouses.Count; i++)
            {
                float sq = (_safehouses[i].Position - fromPos).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = _safehouses[i]; }
            }
            return best;
        }
    }
}

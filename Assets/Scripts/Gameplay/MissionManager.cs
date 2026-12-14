using System.Collections.Generic;
using UnityEngine;

namespace TianjinGTA
{
    public class MissionDefinition
    {
        public string Id;
        public string Title;
        public string Briefing;
        public Vector3 DesiredStart;
        public Vector3[] DesiredCheckpoints;
        public string[] CheckpointNames;
        public int StartWantedLevel;
        public float TimeLimitSeconds;
        public int CashReward;

        public Vector3 SnappedStart;
        public Vector3[] SnappedCheckpoints;
    }

    /// <summary>
    /// 天津海河九桥跨河任务与实时 3D A* GPS 导航管理器：
    /// - 3 条融合真实天津地标、二星封桥动态绕行、双层金钢桥二层高架与五经路地下隧道的挑战任务
    /// - 支持驶入金色任务光圈触发，或按 [G] 键即时接取下一条任务
    /// - 实时根据封桥路障变化重算 3D A* 导航路径供左下角战术小地图绘制金色路线
    /// </summary>
    public class MissionManager : MonoBehaviour
    {
        public static MissionManager Instance { get; private set; }

        public RoadGraph Graph;
        public PlayerController Player;
        public WantedSystem Wanted;

        public MissionDefinition ActiveMission { get; private set; }
        public int ActiveCheckpointIndex { get; private set; }
        public float RemainingTime { get; private set; }
        public int CompletedMissionCount { get; private set; }
        public bool IsMissionActive => ActiveMission != null;

        public Vector3 CurrentObjectivePos
        {
            get
            {
                if (ActiveMission == null || ActiveMission.SnappedCheckpoints == null ||
                    ActiveCheckpointIndex >= ActiveMission.SnappedCheckpoints.Length)
                    return Vector3.zero;
                return ActiveMission.SnappedCheckpoints[ActiveCheckpointIndex];
            }
        }

        public string CurrentObjectiveLabel
        {
            get
            {
                if (ActiveMission == null || ActiveMission.CheckpointNames == null ||
                    ActiveCheckpointIndex >= ActiveMission.CheckpointNames.Length)
                    return "";
                return ActiveMission.CheckpointNames[ActiveCheckpointIndex];
            }
        }

        public IReadOnlyList<MissionDefinition> Missions => _missions;
        public IReadOnlyList<Vector3> CurrentGpsPath => _gpsWorldPoints;

        private readonly List<MissionDefinition> _missions = new List<MissionDefinition>();
        private readonly List<GameObject> _startBeacons = new List<GameObject>();
        private readonly List<Vector3> _gpsWorldPoints = new List<Vector3>(128);
        private GameObject _goalBeacon;
        private Transform _beaconsRoot;
        private int _nextQuickMissionIdx;
        private float _gpsRefreshTimer;
        private int _lastBlockedBridge = -99;
        private float _missionTriggerCooldown = 2.0f;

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

            InitializeMissions();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void InitializeMissions()
        {
            _missions.Clear();
            if (Graph == null || Graph.Nodes.Count == 0) return;

            _beaconsRoot = new GameObject("MissionBeacons").transform;
            _beaconsRoot.SetParent(transform, false);

            _missions.Add(new MissionDefinition
            {
                Id = "M1_JinwanBreakout",
                Title = "解放桥突围 · 津湾急件",
                Briefing = "警方已封锁最近跨河大桥！按 GPS 绕行大沽桥/赤峰桥送达望海楼",
                DesiredStart = new Vector3(535f, 0f, -895f),
                DesiredCheckpoints = new[] { new Vector3(-406f, 0f, 845f) },
                CheckpointNames = new[] { "望海楼天主堂 · 狮子林桥北口" },
                StartWantedLevel = 2,
                TimeLimitSeconds = 135f,
                CashReward = 3000
            });

            _missions.Add(new MissionDefinition
            {
                Id = "M2_JingangViaductTunnel",
                Title = "双层金钢桥 · 隧道脱身",
                Briefing = "冲上金钢桥 +11.5m 二层高架主跨，再穿行五经路地下隧道抵达天津站",
                DesiredStart = new Vector3(-585f, 0f, 360f),
                DesiredCheckpoints = new[]
                {
                    new Vector3(-713.6f, 11.5f, 1051.2f), // 金钢桥 layer=2 上层主跨
                    new Vector3(269.1f, -5.5f, -456.9f),  // 五经路地下暗埋隧道深层
                    new Vector3(315f, 0f, -350f)          // 天津站北侧出口街区
                },
                CheckpointNames = new[]
                {
                    "金钢桥 · 二层高架主跨 (+11.5m)",
                    "五经路地道 · 地下暗埋段 (-5.5m)",
                    "天津站后广场接应点"
                },
                StartWantedLevel = 2,
                TimeLimitSeconds = 160f,
                CashReward = 5000
            });

            _missions.Add(new MissionDefinition
            {
                Id = "M3_TianjinEyeEscape",
                Title = "天津之眼 · 海河极速大逃亡",
                Briefing = "三星全城通缉！从永乐桥天津之眼一路狂飙突围至 337m 津塔金融街",
                DesiredStart = new Vector3(-1085f, 5.5f, 1555f),
                DesiredCheckpoints = new[] { new Vector3(245f, 0f, -1135f) },
                CheckpointNames = new[] { "津塔 337m · 和平路金融街" },
                StartWantedLevel = 3,
                TimeLimitSeconds = 165f,
                CashReward = 8000
            });

            var startMat = MaterialHelper.CreateLitMaterial("MissionStartGold",
                new Color(1.0f, 0.78f, 0.16f), 0.7f, true, new Color(2.2f, 1.55f, 0.28f));

            for (int i = 0; i < _missions.Count; i++)
            {
                var m = _missions[i];
                int startNode = Graph.FindNode3D(m.DesiredStart, 260f, false);
                m.SnappedStart = startNode >= 0 ? Graph.Nodes[startNode].Pos3D : m.DesiredStart;

                m.SnappedCheckpoints = new Vector3[m.DesiredCheckpoints.Length];
                for (int c = 0; c < m.DesiredCheckpoints.Length; c++)
                {
                    int cn = Graph.FindNode3D(m.DesiredCheckpoints[c], 220f, false);
                    m.SnappedCheckpoints[c] = cn >= 0 ? Graph.Nodes[cn].Pos3D : m.DesiredCheckpoints[c];
                }

                var bGo = CreateBeaconVisual("MissionStart_" + m.Id, m.SnappedStart, startMat, 8.5f, 7f);
                _startBeacons.Add(bGo);
            }

            var goalMat = MaterialHelper.CreateLitMaterial("MissionGoalGold",
                new Color(1.0f, 0.84f, 0.22f), 0.75f, true, new Color(2.8f, 1.95f, 0.35f));
            _goalBeacon = CreateBeaconVisual("MissionActiveGoal", Vector3.zero, goalMat, 11.5f, 26f);
            _goalBeacon.SetActive(false);
        }

        private GameObject CreateBeaconVisual(string name, Vector3 pos, Material mat, float ringDiam, float beamHalfH)
        {
            var root = new GameObject(name);
            root.transform.SetParent(_beaconsRoot, false);
            root.transform.position = pos;

            var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "Ring";
            ring.transform.SetParent(root.transform, false);
            ring.transform.localPosition = new Vector3(0f, 0.10f, 0f);
            ring.transform.localScale = new Vector3(ringDiam, 0.08f, ringDiam);
            ring.GetComponent<MeshRenderer>().sharedMaterial = mat;
            ring.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Destroy(ring.GetComponent<Collider>());

            var beam = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beam.name = "SkyBeam";
            beam.transform.SetParent(root.transform, false);
            beam.transform.localPosition = new Vector3(0f, beamHalfH, 0f);
            beam.transform.localScale = new Vector3(0.85f, beamHalfH, 0.85f);
            beam.GetComponent<MeshRenderer>().sharedMaterial = mat;
            beam.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Destroy(beam.GetComponent<Collider>());

            return root;
        }

        private void Update()
        {
            if (_missions.Count == 0) return;
            if (Player == null) Player = PlayerController.Instance;
            if (Wanted == null) Wanted = WantedSystem.Instance;
            if (Player == null) return;

            if (_missionTriggerCooldown > 0f) _missionTriggerCooldown -= Time.deltaTime;

            // G 键快捷接取下一条跨河挑战任务
            if (Input.GetKeyDown(KeyCode.G))
            {
                if (!IsMissionActive)
                {
                    int pick = _nextQuickMissionIdx % _missions.Count;
                    _nextQuickMissionIdx = (_nextQuickMissionIdx + 1) % _missions.Count;
                    StartMission(pick);
                }
                else
                {
                    // 已在任务中再按 G 可切换下一条任务
                    int pick = _nextQuickMissionIdx % _missions.Count;
                    _nextQuickMissionIdx = (_nextQuickMissionIdx + 1) % _missions.Count;
                    StartMission(pick);
                }
            }

            Vector3 pPos = Player.Vehicle != null ? Player.Vehicle.transform.position : Player.transform.position;

            if (!IsMissionActive)
            {
                if (_missionTriggerCooldown <= 0f)
                {
                    for (int i = 0; i < _missions.Count; i++)
                    {
                        if ((pPos - _missions[i].SnappedStart).sqrMagnitude < 9.5f * 9.5f)
                        {
                            StartMission(i);
                            break;
                        }
                    }
                }
                return;
            }

            // 任务进行中：倒计时、检查点判定与实时 3D A* GPS 刷新
            RemainingTime -= Time.deltaTime;
            if (RemainingTime <= 0f)
            {
                FailCurrentMission("超时未送达目标点");
                return;
            }

            Vector3 goal = CurrentObjectivePos;
            float horizDist = Vector2.Distance(new Vector2(pPos.x, pPos.z), new Vector2(goal.x, goal.z));
            float vertDist = Mathf.Abs(pPos.y - goal.y);

            // 高度差 < 4.5m 确保金钢桥上层 (+11.5m) 与五经路隧道 (-5.5m) 必须真走对应层才能打卡！
            if (horizDist < 14.5f && vertDist < 4.5f)
            {
                AdvanceCheckpoint();
                return;
            }

            int curBlocked = Wanted != null ? Wanted.BlockedBridgeIndex : -1;
            _gpsRefreshTimer -= Time.deltaTime;
            if (_gpsRefreshTimer <= 0f || curBlocked != _lastBlockedBridge)
            {
                _lastBlockedBridge = curBlocked;
                _gpsRefreshTimer = 0.55f;
                RefreshGpsRoute(pPos, goal);
            }
        }

        public void StartMission(int missionIndex)
        {
            if (missionIndex < 0 || missionIndex >= _missions.Count) return;

            ActiveMission = _missions[missionIndex];
            ActiveCheckpointIndex = 0;
            RemainingTime = ActiveMission.TimeLimitSeconds;
            _missionTriggerCooldown = 3.0f;

            for (int i = 0; i < _startBeacons.Count; i++)
                if (_startBeacons[i] != null) _startBeacons[i].SetActive(false);

            if (_goalBeacon != null)
            {
                _goalBeacon.transform.position = CurrentObjectivePos;
                _goalBeacon.SetActive(true);
            }

            if (Wanted != null && Wanted.Level < ActiveMission.StartWantedLevel)
                Wanted.StartAtLevel(ActiveMission.StartWantedLevel);

            Vector3 pPos = Player != null
                ? (Player.Vehicle != null ? Player.Vehicle.transform.position : Player.transform.position)
                : ActiveMission.SnappedStart;
            RefreshGpsRoute(pPos, CurrentObjectivePos);

            ProceduralAudioSystem.Instance?.PlayChime(AudioChimeKind.MissionStart);
            GameHudUI.Instance?.ShowBanner(
                $"任务开启 · {ActiveMission.Title}",
                ActiveMission.Briefing,
                new Color(1.0f, 0.80f, 0.20f), 3.8f);
        }

        private void AdvanceCheckpoint()
        {
            ActiveCheckpointIndex++;
            if (ActiveMission == null) return;

            if (ActiveCheckpointIndex >= ActiveMission.SnappedCheckpoints.Length)
            {
                CompleteCurrentMission();
                return;
            }

            if (_goalBeacon != null)
                _goalBeacon.transform.position = CurrentObjectivePos;

            Vector3 pPos = Player.Vehicle != null ? Player.Vehicle.transform.position : Player.transform.position;
            RefreshGpsRoute(pPos, CurrentObjectivePos);
            ProceduralAudioSystem.Instance?.PlayChime(AudioChimeKind.MissionStart);
            GameHudUI.Instance?.ShowBanner(
                "检查点通过！",
                $"下一目标：{CurrentObjectiveLabel}",
                new Color(1.0f, 0.84f, 0.25f), 2.4f);
        }

        public void CompleteCurrentMission()
        {
            if (ActiveMission == null) return;
            var done = ActiveMission;
            ActiveMission = null;
            CompletedMissionCount++;
            _gpsWorldPoints.Clear();
            _missionTriggerCooldown = 4.0f;

            if (_goalBeacon != null) _goalBeacon.SetActive(false);
            for (int i = 0; i < _startBeacons.Count; i++)
                if (_startBeacons[i] != null) _startBeacons[i].SetActive(true);

            GameSessionManager.Instance?.AddCash(done.CashReward);
            ProceduralAudioSystem.Instance?.PlayChime(AudioChimeKind.MissionComplete);
            GameHudUI.Instance?.ShowBanner(
                "任务圆满完成 MISSION PASSED",
                $"{done.Title} · 赏金到账 +¥{done.CashReward:N0}",
                new Color(0.22f, 0.96f, 0.56f), 4.2f);
        }

        public void FailCurrentMission(string reason)
        {
            if (ActiveMission == null) return;
            var failed = ActiveMission;
            ActiveMission = null;
            _gpsWorldPoints.Clear();
            _missionTriggerCooldown = 3.5f;

            if (_goalBeacon != null) _goalBeacon.SetActive(false);
            for (int i = 0; i < _startBeacons.Count; i++)
                if (_startBeacons[i] != null) _startBeacons[i].SetActive(true);

            GameHudUI.Instance?.ShowBanner(
                "任务失败 MISSION FAILED",
                $"{failed.Title}：{reason}",
                new Color(0.95f, 0.26f, 0.26f), 3.4f);
        }

        public void RefreshGpsRoute(Vector3 fromWorld, Vector3 toWorld)
        {
            _gpsWorldPoints.Clear();
            if (Graph == null || Graph.Nodes.Count == 0) return;

            int fromNode = Graph.FindNode3D(fromWorld, 320f, true);
            int toNode = Graph.FindNode3D(toWorld, 320f, true);
            if (fromNode < 0 || toNode < 0) return;

            var nodeIds = Graph.FindPath(fromNode, toNode);
            if (nodeIds == null || nodeIds.Count == 0) return;

            _gpsWorldPoints.Add(fromWorld);
            for (int i = 0; i < nodeIds.Count; i++)
                _gpsWorldPoints.Add(Graph.Nodes[nodeIds[i]].Pos3D);
        }
    }
}

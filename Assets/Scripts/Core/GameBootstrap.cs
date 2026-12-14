using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace TianjinGTA
{
    /// <summary>
    /// 运行时唯一装配入口：从 RoadGraphAsset 加载三维分层路网，
    /// 并按固定顺序创建相机、玩家、初始座驾以及通缉/音效/车流/会话/任务/HUD 系统。
    /// </summary>
    public class GameBootstrap : MonoBehaviour
    {
        public static RoadGraph Graph { get; private set; }

        public RoadGraphAsset GraphAsset;

        private CarController _playerCar;
        private PlayerController _player;
        private WantedSystem _wanted;

        private void Awake()
        {
            Graph = GraphAsset != null ? RoadGraph.FromAsset(GraphAsset) : new RoadGraph();

            ComputeInitialSpawnPose(Graph, out Vector3 carPos, out float carYaw);

            // 1) 系统节点
            var systems = new GameObject("Systems");
            var policeRoot = new GameObject("Police").transform;
            policeRoot.SetParent(systems.transform, false);
            var blockRoot = new GameObject("Blockades").transform;
            blockRoot.SetParent(systems.transform, false);

            _wanted = systems.AddComponent<WantedSystem>();
            _wanted.Graph = Graph;
            _wanted.PoliceRoot = policeRoot;
            _wanted.BlockadeRoot = blockRoot;
            _wanted.StartAtLevel(1);

            if (DayNightController.Instance == null && Object.FindAnyObjectByType<DayNightController>() == null)
                systems.AddComponent<DayNightController>();

            var audioSys = systems.AddComponent<ProceduralAudioSystem>();

            // 2) 相机
            var camGo = new GameObject("MainCamera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            camGo.AddComponent<AudioListener>();
            cam.fieldOfView = 62f;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 4200f;
            var uacd = cam.GetUniversalAdditionalCameraData();
            if (uacd != null) uacd.renderPostProcessing = true;
            var tpc = camGo.AddComponent<ThirdPersonCamera>();

            // 3) 玩家与初始座驾
            var playerGo = new GameObject("Player");
            _player = playerGo.AddComponent<PlayerController>();
            _player.Cam = cam;

            _playerCar = CarFactory.CreateArchetype("PlayerCar", null, VehicleKind.PlayerSport, 0, carPos, carYaw);
            _playerCar.MaxSpeed = 44f;

            playerGo.transform.position = _playerCar.transform.position + Vector3.up * 1.0f;
            tpc.SetTarget(playerGo.transform, false);
            _wanted.PlayerTarget = playerGo.transform;
            _player.EnterVehicle(_playerCar);

            // 4) 玩法与 HUD 子系统绑定
            audioSys.Player = _player;
            audioSys.Wanted = _wanted;

            var traffic = systems.AddComponent<TrafficManager>();
            traffic.Graph = Graph;
            traffic.PlayerTarget = _player.transform;

            var session = systems.AddComponent<GameSessionManager>();
            session.Graph = Graph;
            session.Player = _player;
            session.Wanted = _wanted;
            session.PrimaryPlayerCar = _playerCar;

            var missions = systems.AddComponent<MissionManager>();
            missions.Graph = Graph;
            missions.Player = _player;
            missions.Wanted = _wanted;

            var hud = systems.AddComponent<GameHudUI>();
            hud.Graph = Graph;
            hud.Player = _player;
            hud.Wanted = _wanted;
        }

        public static void ComputeInitialSpawnPose(RoadGraph graph, out Vector3 carPos, out float carYaw)
        {
            carPos = new Vector3(560f, 0.1f, -860f);
            carYaw = -25f;
            if (graph == null || graph.Nodes.Count == 0) return;

            Vector3 desiredSpawn = new Vector3(585f, 0f, -875f);
            int spawnNode = graph.FindNode3D(desiredSpawn, 250f, false);
            if (spawnNode < 0) return;

            carPos = graph.Nodes[spawnNode].Pos3D + Vector3.up * 0.08f;
            var neighbours = graph.Nodes[spawnNode].Neighbours;
            if (neighbours.Count == 0) return;

            Vector3 jiefang = new Vector3(558.5f, 3.9f, -811.0f);
            int bestNb = neighbours[0];
            float bestD = float.MaxValue;
            for (int i = 0; i < neighbours.Count; i++)
            {
                int nb = neighbours[i];
                float d = (graph.Nodes[nb].Pos3D - jiefang).sqrMagnitude;
                if (d < bestD) { bestD = d; bestNb = nb; }
            }
            Vector3 dir = graph.Nodes[bestNb].Pos3D - graph.Nodes[spawnNode].Pos3D;
            if (dir.sqrMagnitude > 0.1f)
                carYaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
        }

        private void Update()
        {
            if (_wanted == null || _wanted.PlayerTarget == null) return;

            if (Input.GetKeyDown(KeyCode.T))
                _wanted.StartAtLevel(Mathf.Max(2, _wanted.Level));
            if (Input.GetKeyDown(KeyCode.Y))
                _wanted.StartAtLevel(3);
            if (Input.GetKeyDown(KeyCode.R))
                _wanted.StartAtLevel(0);
        }
    }
}

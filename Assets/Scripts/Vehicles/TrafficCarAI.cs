using System.Collections.Generic;
using UnityEngine;

namespace TianjinGTA
{
    /// <summary>
    /// 市民社会车辆 AI：沿 3D 分层路网顺向巡航（遵守单行道/双幅跨河大桥与右侧靠右行驶习惯），
    /// 具备前方跟车刹车避让、路口减速与被玩家 F 键拦截抢车交接能力。
    /// </summary>
    public class TrafficCarAI : MonoBehaviour
    {
        public RoadGraph Graph;
        public int PrevNode = -1;
        public int CurNode = -1;
        public int NextNode = -1;
        public float CruiseSpeed = 15.5f; // m/s (~56 km/h)
        public float StuckTimer { get; private set; }

        private CarController _car;
        private float _laneRightOffset = 1.6f;
        private readonly List<int> _candidates = new List<int>(8);

        public CarController Car => _car;

        private void Awake()
        {
            _car = GetComponent<CarController>();
        }

        public void SetupRoute(RoadGraph graph, int startNode, int nextNode)
        {
            Graph = graph;
            PrevNode = startNode;
            CurNode = startNode;
            NextNode = nextNode;
            StuckTimer = 0f;
            UpdateLaneOffset(startNode, nextNode);
        }

        private void Update()
        {
            if (_car == null) _car = GetComponent<CarController>();
            if (_car == null || _car.IsWrecked || Graph == null || Graph.Nodes.Count == 0)
            {
                if (_car != null) _car.SetInput(0f, 0f, true);
                return;
            }

            if (CurNode < 0 || NextNode < 0 || NextNode >= Graph.Nodes.Count)
            {
                CurNode = Graph.FindNode3D(transform.position, 160f, true);
                if (CurNode < 0) { _car.SetInput(0f, 0f, true); return; }
                NextNode = PickNextNode(CurNode, PrevNode);
                if (NextNode < 0) { _car.SetInput(0f, 0f, true); return; }
                UpdateLaneOffset(CurNode, NextNode);
            }

            Vector3 a = Graph.Nodes[CurNode].Pos3D;
            Vector3 b = Graph.Nodes[NextNode].Pos3D;
            Vector3 seg = b - a;
            Vector3 flatDir = new Vector3(seg.x, 0f, seg.z);
            Vector3 right = flatDir.sqrMagnitude > 0.01f
                ? new Vector3(flatDir.z, 0f, -flatDir.x).normalized
                : transform.right;

            Vector3 targetPt = b + right * _laneRightOffset;
            float horizDist = Vector2.Distance(new Vector2(transform.position.x, transform.position.z),
                                               new Vector2(targetPt.x, targetPt.z));
            float vertDist = Mathf.Abs(transform.position.y - b.y);

            if (horizDist < 10.5f && vertDist < 4.5f)
            {
                int chosen = PickNextNode(NextNode, CurNode);
                PrevNode = CurNode;
                CurNode = NextNode;
                NextNode = chosen >= 0 ? chosen : PrevNode;
                UpdateLaneOffset(CurNode, NextNode);
                b = Graph.Nodes[NextNode].Pos3D;
                seg = b - a;
                flatDir = new Vector3(seg.x, 0f, seg.z);
                right = flatDir.sqrMagnitude > 0.01f
                    ? new Vector3(flatDir.z, 0f, -flatDir.x).normalized
                    : transform.right;
                targetPt = b + right * _laneRightOffset;
            }

            Vector3 toAim = targetPt - transform.position;
            toAim.y = 0f;
            if (toAim.sqrMagnitude < 0.25f)
            {
                _car.SetInput(0.2f, 0f, false);
                return;
            }

            float angle = Vector3.SignedAngle(transform.forward, toAim, Vector3.up);
            float steer = Mathf.Clamp(angle / 32f, -1f, 1f);

            // 前方障碍车/玩家探测跟车制动
            bool obstacleClose = DetectForwardObstacle(out float obsDist);
            if (obstacleClose && obsDist < 8.5f)
            {
                _car.SetInput(0f, steer * 0.5f, true);
                StuckTimer += Time.deltaTime * 0.35f;
                return;
            }

            float desiredSpeed = CruiseSpeed;
            if (Mathf.Abs(angle) > 40f) desiredSpeed *= 0.52f;
            else if (Mathf.Abs(angle) > 20f) desiredSpeed *= 0.76f;
            if (obstacleClose) desiredSpeed *= Mathf.Clamp01((obsDist - 7f) / 11f);

            float curSpeedMs = _car.SpeedKmh / 3.6f;
            float throttle = curSpeedMs < desiredSpeed ? Mathf.Clamp01((desiredSpeed - curSpeedMs) * 0.35f + 0.28f) : 0f;
            bool brake = curSpeedMs > desiredSpeed + 3.5f;

            _car.SetInput(throttle, steer, brake);

            if (_car.SpeedKmh < 2.2f && throttle > 0.25f)
                StuckTimer += Time.deltaTime;
            else
                StuckTimer = Mathf.Max(0f, StuckTimer - Time.deltaTime * 2f);
        }

        private bool DetectForwardObstacle(out float distance)
        {
            distance = 999f;
            Vector3 origin = transform.position + transform.up * 0.85f + transform.forward * 2.15f;
            if (Physics.SphereCast(origin, 0.72f, transform.forward, out var hit, 14.5f))
            {
                if (hit.collider == null || hit.collider.transform.IsChildOf(transform)) return false;
                if (hit.normal.y > 0.55f) return false; // 忽略前方引桥上坡坡面
                if (hit.collider.GetComponentInParent<CarController>() != null ||
                    hit.collider.GetComponentInParent<PlayerController>() != null)
                {
                    distance = hit.distance;
                    return true;
                }
                if (hit.distance < 4.5f)
                {
                    distance = hit.distance;
                    return true;
                }
            }
            return false;
        }

        public int PickNextNode(int fromNode, int avoidPrev)
        {
            if (Graph == null || fromNode < 0 || fromNode >= Graph.Nodes.Count) return -1;
            var node = Graph.Nodes[fromNode];
            if (node.Links.Count == 0) return -1;

            _candidates.Clear();
            // 优先选顺向（CostScale <= 1.08f）且未被路障封锁的邻居
            for (int i = 0; i < node.Links.Count; i++)
            {
                var lk = node.Links[i];
                if (lk.To == avoidPrev) continue;
                if (Graph.IsBlocked(lk.To)) continue;
                if (lk.CostScale <= 1.08f) _candidates.Add(lk.To);
            }

            if (_candidates.Count == 0)
            {
                for (int i = 0; i < node.Links.Count; i++)
                {
                    int nb = node.Links[i].To;
                    if (nb != avoidPrev && !Graph.IsBlocked(nb))
                        _candidates.Add(nb);
                }
            }

            if (_candidates.Count == 0) return avoidPrev >= 0 ? avoidPrev : node.Links[0].To;
            return _candidates[Random.Range(0, _candidates.Count)];
        }

        private void UpdateLaneOffset(int fromNode, int toNode)
        {
            _laneRightOffset = 0f;
            if (Graph == null || fromNode < 0 || toNode < 0 || fromNode >= Graph.Nodes.Count || toNode >= Graph.Nodes.Count)
                return;

            var na = Graph.Nodes[fromNode];
            float width = 10f;
            for (int i = 0; i < na.Links.Count; i++)
            {
                if (na.Links[i].To == toNode) { width = na.Links[i].Width; break; }
            }

            // 检查反向边是否为正常双向道路（CostScale <= 1.08f）
            bool twoWay = false;
            var nb = Graph.Nodes[toNode];
            for (int i = 0; i < nb.Links.Count; i++)
            {
                if (nb.Links[i].To == fromNode && nb.Links[i].CostScale <= 1.08f)
                {
                    twoWay = true;
                    break;
                }
            }

            if (twoWay && width >= 8.5f)
                _laneRightOffset = Mathf.Clamp(width * 0.20f, 1.4f, 2.6f);
            else
                _laneRightOffset = 0f;
        }
    }
}

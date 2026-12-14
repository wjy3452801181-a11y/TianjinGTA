using UnityEngine;
using System.Collections.Generic;

namespace TianjinGTA
{
    /// <summary>
    /// 3D 路网警车 AI：在多层立交、双层桥与地下隧道拓扑上寻路追逐玩家，
    /// 按高程判定视线并绕开封锁桥梁，卡死时倒车脱困。
    /// </summary>
    public class PoliceCarAI : MonoBehaviour
    {
        public static readonly List<PoliceCarAI> Active = new List<PoliceCarAI>(16);

        public enum AIState { Patrol, Chase, Search }

        public RoadGraph Graph;
        public Transform Target;
        public WantedSystem Wanted;

        public AIState State = AIState.Patrol;
        public float SpeedCap = 46f;
        public float AggroRange = 95f;

        private CarController _car;
        private List<int> _path = new List<int>();
        private int _pathIndex;
        private float _repathTimer;
        private Vector3 _lastTargetPos;
        private float _stuckTimer;
        private float _reverseTimer;
        private float _reverseSteer;
        private float _patrolTimer;
        private float _sightMemory;
        private float _dispatchTimer;
        private float _searchTimeout;
        private Vector3 _lastKnown;

        private void Awake()
        {
            if (!Active.Contains(this)) Active.Add(this);
            _car = GetComponent<CarController>();
            if (_car != null) _car.MaxSpeed = Mathf.Min(_car.MaxSpeed, SpeedCap);
        }

        private void OnDestroy()
        {
            Active.Remove(this);
        }

        public void NotifyDispatch(Vector3 targetPos)
        {
            _lastKnown = targetPos;
            _sightMemory = 6.0f;
            _dispatchTimer = 3.5f;
            State = AIState.Chase;
        }

        private void Update()
        {
            if (_car == null) return;
            if (Target == null) { _car.SetInput(0f, 0f, true); return; }

            if (_reverseTimer > 0f)
            {
                _reverseTimer -= Time.deltaTime;
                _car.SetInput(-0.85f, _reverseSteer, false);
                return;
            }

            Vector3 targetPos = Target.position;
            float distToTarget = Vector3.Distance(transform.position, targetPos);
            bool sameElevationBand = Mathf.Abs(transform.position.y - targetPos.y) < 3.8f;

            bool sees = sameElevationBand && distToTarget < AggroRange && HasLineOfSight(targetPos);
            bool activeWanted = Wanted != null && Wanted.Level > 0 && distToTarget < 650f;

            if (activeWanted)
            {
                if (sees)
                {
                    _lastKnown = targetPos;
                    _sightMemory = 5.5f;
                    State = AIState.Chase;
                }
                else if (_sightMemory > 0f)
                {
                    _sightMemory -= Time.deltaTime;
                    _lastKnown = targetPos;
                    State = AIState.Chase;
                }
                else
                {
                    State = AIState.Search;
                    _dispatchTimer -= Time.deltaTime;
                    if (_dispatchTimer <= 0f)
                    {
                        _dispatchTimer = 3.5f;
                        _lastKnown = targetPos;
                    }
                }
            }
            else
            {
                if (State == AIState.Chase)
                {
                    State = AIState.Search;
                    _searchTimeout = 8f;
                    _path.Clear();
                    _repathTimer = 0f;
                }
                else if (State == AIState.Search)
                {
                    _searchTimeout -= Time.deltaTime;
                    if (_searchTimeout <= 0f || Vector3.Distance(transform.position, _lastKnown) < 18f)
                    {
                        State = AIState.Patrol;
                        _path.Clear();
                        _patrolTimer = 0f;
                    }
                }
            }

            if (State == AIState.Chase) Chase(targetPos, distToTarget, sameElevationBand);
            else if (State == AIState.Search) Chase(_lastKnown, Vector3.Distance(transform.position, _lastKnown), false);
            else Patrol();

            if (_car.SpeedKmh < 3.5f && Mathf.Abs(_car.Throttle) > 0.2f)
            {
                _stuckTimer += Time.deltaTime;
                if (_stuckTimer > 1.5f)
                {
                    _reverseTimer = 1.2f;
                    _reverseSteer = _car.Steer >= 0f ? -0.9f : 0.9f;
                    _stuckTimer = 0f;
                    _repathTimer = 0f;
                }
            }
            else
            {
                _stuckTimer = 0f;
            }
        }

        private void Chase(Vector3 goalPos, float distToGoal, bool sameElevationBand)
        {
            _repathTimer -= Time.deltaTime;
            bool targetMoved = (goalPos - _lastTargetPos).sqrMagnitude > 324f;
            if (_repathTimer <= 0f || targetMoved || _path.Count == 0)
            {
                RecalculatePath(goalPos);
                _repathTimer = 1.0f;
                _lastTargetPos = goalPos;
            }

            Vector3 aimPoint;
            if (State == AIState.Chase && sameElevationBand && distToGoal < 24f && HasLineOfSight(goalPos))
            {
                aimPoint = goalPos;
            }
            else if (!TryGetLookaheadPoint(16f + _car.SpeedKmh * 0.26f, out aimPoint))
            {
                aimPoint = goalPos;
            }

            DriveToward(aimPoint, sameElevationBand ? distToGoal : 999f);
        }

        private void Patrol()
        {
            _patrolTimer -= Time.deltaTime;
            if (_path.Count == 0 || _patrolTimer <= 0f)
            {
                _patrolTimer = 7f;
                PickPatrolTarget();
            }
            if (!TryGetLookaheadPoint(16f, out Vector3 aim)) return;
            DriveToward(aim, 999f);
        }

        private void PickPatrolTarget()
        {
            if (Graph == null || Graph.Nodes.Count == 0) return;
            int from = Graph.FindNode3D(transform.position, 220f, true);
            if (from < 0) return;

            int to = -1;
            Vector2 selfFlat = new Vector2(transform.position.x, transform.position.z);
            for (int attempt = 0; attempt < 40; attempt++)
            {
                int cand = Random.Range(0, Graph.Nodes.Count);
                if (Graph.IsBlocked(cand)) continue;
                float d = Vector2.Distance(Graph.Nodes[cand].Pos, selfFlat);
                if (d > 90f && d < 320f) { to = cand; break; }
            }
            if (to < 0) to = from;
            _path = Graph.FindPath(from, to);
            _pathIndex = 0;
        }

        private void RecalculatePath(Vector3 targetPos)
        {
            if (Graph == null || Graph.Nodes.Count == 0) return;
            int from = Graph.FindNode3D(transform.position, 320f, true);
            int to = Graph.FindNode3D(targetPos, 320f, true);
            if (from < 0 || to < 0) return;
            _path = Graph.FindPath(from, to);
            _pathIndex = 0;
        }

        private bool TryGetLookaheadPoint(float lookahead, out Vector3 result)
        {
            result = Vector3.zero;
            if (Graph == null || _path == null || _path.Count == 0) return false;

            Vector3 selfPos = transform.position;
            Vector2 selfFlat = new Vector2(selfPos.x, selfPos.z);
            while (_pathIndex < _path.Count - 1)
            {
                Vector3 wp = Graph.Nodes[_path[_pathIndex]].Pos3D;
                float horiz = Vector2.Distance(new Vector2(wp.x, wp.z), selfFlat);
                float vert = Mathf.Abs(wp.y - selfPos.y);
                // 高度差 < 4.2m 才算到达该路径点，避免在地面误推进头顶高架的路径点
                if (horiz < 12f && vert < 4.2f) _pathIndex++;
                else break;
            }

            float acc = 0f;
            Vector3 prev = selfPos;
            for (int i = _pathIndex; i < _path.Count; i++)
            {
                Vector3 np = Graph.Nodes[_path[i]].Pos3D;
                float segLen = Vector3.Distance(prev, np);
                if (acc + segLen >= lookahead && segLen > 0.01f)
                {
                    float t = (lookahead - acc) / segLen;
                    result = Vector3.Lerp(prev, np, t);
                    return true;
                }
                acc += segLen;
                prev = np;
            }

            result = Graph.Nodes[_path[_path.Count - 1]].Pos3D;
            return true;
        }

        private void DriveToward(Vector3 aim, float distToTarget)
        {
            Vector3 toAim = aim - transform.position;
            toAim.y = 0f;
            if (toAim.sqrMagnitude < 0.5f) { _car.SetInput(0.25f, 0f, false); return; }

            float angle = Vector3.SignedAngle(transform.forward, toAim, Vector3.up);
            float steer = Mathf.Clamp(angle / 36f, -1f, 1f);

            float throttle = 1f;
            if (Mathf.Abs(angle) > 55f) throttle = 0.35f;
            else if (Mathf.Abs(angle) > 25f) throttle = 0.7f;

            if (State == AIState.Chase && distToTarget < 24f)
            {
                throttle = 1f;
                steer = Mathf.Clamp(angle / 22f, -1f, 1f);
            }

            Vector3 sensorOrigin = transform.position + transform.up * 0.9f;
            bool leftBlocked = CheckObstacleRay(sensorOrigin - transform.right * 0.8f, transform.forward, 8.5f, distToTarget < 24f);
            bool rightBlocked = CheckObstacleRay(sensorOrigin + transform.right * 0.8f, transform.forward, 8.5f, distToTarget < 24f);
            if (leftBlocked && !rightBlocked) steer = Mathf.Clamp(steer + 0.55f, -1f, 1f);
            else if (rightBlocked && !leftBlocked) steer = Mathf.Clamp(steer - 0.55f, -1f, 1f);
            else if (leftBlocked && rightBlocked) throttle *= 0.45f;

            _car.SetInput(throttle, steer, false);
        }

        private bool CheckObstacleRay(Vector3 origin, Vector3 dir, float range, bool ignoreTargetCar)
        {
            if (!Physics.Raycast(origin, dir, out var hit, range)) return false;
            if (hit.collider.transform.IsChildOf(transform)) return false;
            if (hit.normal.y > 0.55f) return false;
            if (ignoreTargetCar && Target != null &&
                (hit.collider.transform.IsChildOf(Target) || Target.IsChildOf(hit.collider.transform)))
            {
                return false;
            }
            return true;
        }

        private bool HasLineOfSight(Vector3 targetPos)
        {
            Vector3 a = transform.position + Vector3.up * 1.6f;
            Vector3 b = targetPos + Vector3.up * 1.0f;
            Vector3 d = b - a;
            float dist = d.magnitude;
            if (dist < 0.5f) return true;
            if (Physics.Raycast(a, d / dist, out var hit, dist))
            {
                if (hit.collider.transform.IsChildOf(transform)) return true;
                if (hit.collider.GetComponentInParent<CarController>() != null) return true;
                if (hit.collider.GetComponentInParent<PlayerController>() != null) return true;
                return false;
            }
            return true;
        }
    }
}

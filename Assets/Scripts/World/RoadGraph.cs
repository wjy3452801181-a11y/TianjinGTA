using System;
using System.Collections.Generic;
using UnityEngine;

namespace TianjinGTA
{
    /// <summary>
    /// 三维分层道路网络图：从持久化的 RoadGraphAsset 反序列化高架、双层桥与地下隧道拓扑，
    /// 提供高度加权最近节点查询与二叉最小堆 A* 最短路检索。
    /// </summary>
    public class RoadGraph
    {
        public struct EdgeLink
        {
            public int To;
            public float CostScale;
            public int NameIdx;
            public float Width;
        }

        public class Node
        {
            public Vector3 Pos3D;
            public Vector2 Pos
            {
                get => new Vector2(Pos3D.x, Pos3D.z);
                set => Pos3D = new Vector3(value.x, Pos3D.y, value.y);
            }
            public int Layer;
            public List<int> Neighbours = new List<int>();
            public List<EdgeLink> Links = new List<EdgeLink>();
            public bool OnBridge;
            public bool InTunnel;
            public int BridgeId = -1;
        }

        public class BridgeRuntimeInfo
        {
            public int Id;
            public string Name;
            public int Layer;
            public Vector3 Center3D;
            public Vector2 AcrossDir; // 跨河车流方向
            public Vector2 FlowDir;   // 顺河/桥宽方向
            public float Width;
            public bool GoodForRoadblock;
            public int[] RoadblockNodeIds = Array.Empty<int>();
        }

        public List<Node> Nodes = new List<Node>();
        public List<BridgeRuntimeInfo> Bridges = new List<BridgeRuntimeInfo>();
        public string[] RoadNames = Array.Empty<string>();

        private readonly HashSet<int> _blocked = new HashSet<int>();
        private readonly Dictionary<long, List<int>> _cell = new Dictionary<long, List<int>>();
        private const float CellSize = 60f;

        public void SetBlocked(int nodeId, bool blocked)
        {
            if (nodeId < 0 || nodeId >= Nodes.Count) return;
            if (blocked) _blocked.Add(nodeId); else _blocked.Remove(nodeId);
        }

        public bool IsBlocked(int nodeId) => _blocked.Contains(nodeId);

        public static RoadGraph FromAsset(RoadGraphAsset asset)
        {
            var g = new RoadGraph
            {
                RoadNames = asset != null && asset.RoadNames != null ? asset.RoadNames : Array.Empty<string>()
            };
            if (asset == null || asset.Nodes == null) return g;

            g.Nodes.Capacity = asset.Nodes.Length;
            for (int i = 0; i < asset.Nodes.Length; i++)
            {
                var src = asset.Nodes[i];
                var n = new Node
                {
                    Pos3D = new Vector3(src.x, src.y, src.z),
                    Layer = src.layer,
                    OnBridge = src.onBridge,
                    InTunnel = src.inTunnel,
                    BridgeId = src.bridgeId
                };
                g.Nodes.Add(n);
                g.RegisterCell(n.Pos, i);
            }

            if (asset.Edges != null)
            {
                for (int i = 0; i < asset.Edges.Length; i++)
                {
                    var e = asset.Edges[i];
                    if (e.a < 0 || e.a >= g.Nodes.Count || e.b < 0 || e.b >= g.Nodes.Count) continue;
                    g.AddDirectedLink(e.a, e.b, 1.0f, e.nameIdx, e.width);
                    // 单行道逆向施加 1.85 倍代价：优先顺行，同时保证任意两点在封桥等极端情况下仍连通
                    g.AddDirectedLink(e.b, e.a, e.oneway ? 1.85f : 1.0f, e.nameIdx, e.width);
                }
            }

            if (asset.Bridges != null)
            {
                for (int i = 0; i < asset.Bridges.Length; i++)
                {
                    var b = asset.Bridges[i];
                    Vector2 across = new Vector2(b.acrossX, b.acrossZ);
                    if (across.sqrMagnitude < 1e-4f) across = new Vector2(0.7f, 0.7f);
                    else across.Normalize();
                    Vector2 flow = new Vector2(-across.y, across.x);

                    g.Bridges.Add(new BridgeRuntimeInfo
                    {
                        Id = b.id,
                        Name = b.name,
                        Layer = b.layer,
                        Center3D = new Vector3(b.centerX, b.centerY, b.centerZ),
                        AcrossDir = across,
                        FlowDir = flow,
                        Width = b.width,
                        GoodForRoadblock = b.goodForRoadblock,
                        RoadblockNodeIds = b.roadblockNodeIds ?? Array.Empty<int>()
                    });
                }
            }

            return g;
        }

        private void AddDirectedLink(int a, int b, float costScale, int nameIdx, float width)
        {
            if (a == b) return;
            var na = Nodes[a];
            for (int i = 0; i < na.Links.Count; i++)
            {
                if (na.Links[i].To == b)
                {
                    if (costScale < na.Links[i].CostScale)
                        na.Links[i] = new EdgeLink { To = b, CostScale = costScale, NameIdx = nameIdx, Width = width };
                    return;
                }
            }
            na.Neighbours.Add(b);
            na.Links.Add(new EdgeLink { To = b, CostScale = costScale, NameIdx = nameIdx, Width = width });
        }

        // ── 3D 空间哈希查询（高度差加权防止上下层串层吸附）──────

        private static long Key(int cx, int cy) => ((long)cx << 32) ^ (uint)cy;

        private void RegisterCell(Vector2 p, int nodeId)
        {
            int cx = Mathf.FloorToInt(p.x / CellSize);
            int cy = Mathf.FloorToInt(p.y / CellSize);
            long k = Key(cx, cy);
            if (!_cell.TryGetValue(k, out var list))
            {
                list = new List<int>();
                _cell[k] = list;
            }
            list.Add(nodeId);
        }

        /// <summary>
        /// 3D 分层最近节点查询：高度差乘 3.8 倍权重，使重叠的双层桥或高架/地道能匹配到当前所在层。
        /// </summary>
        public int FindNode3D(Vector3 worldPos, float maxDist = 260f, bool excludeBlocked = false)
        {
            if (Nodes.Count == 0) return -1;
            int best = -1;
            float bestScore = maxDist >= 1e8f ? float.MaxValue : maxDist * maxDist;

            int range = maxDist > CellSize * 7f ? -1 : Mathf.Max(1, Mathf.CeilToInt(maxDist / CellSize));
            if (range < 0)
            {
                for (int id = 0; id < Nodes.Count; id++)
                {
                    if (excludeBlocked && _blocked.Contains(id)) continue;
                    Vector3 np = Nodes[id].Pos3D;
                    float dx = np.x - worldPos.x;
                    float dy = (np.y - worldPos.y) * 3.8f;
                    float dz = np.z - worldPos.z;
                    float score = dx * dx + dy * dy + dz * dz;
                    if (score < bestScore) { bestScore = score; best = id; }
                }
                return best;
            }

            int cx = Mathf.FloorToInt(worldPos.x / CellSize);
            int cy = Mathf.FloorToInt(worldPos.z / CellSize);
            for (int dxCell = -range; dxCell <= range; dxCell++)
            {
                for (int dyCell = -range; dyCell <= range; dyCell++)
                {
                    long k = Key(cx + dxCell, cy + dyCell);
                    if (!_cell.TryGetValue(k, out var list)) continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        int id = list[i];
                        if (excludeBlocked && _blocked.Contains(id)) continue;
                        Vector3 np = Nodes[id].Pos3D;
                        float dx = np.x - worldPos.x;
                        float dy = (np.y - worldPos.y) * 3.8f;
                        float dz = np.z - worldPos.z;
                        float score = dx * dx + dy * dy + dz * dz;
                        if (score < bestScore) { bestScore = score; best = id; }
                    }
                }
            }
            return best;
        }

        public string FindNearestRoadName(Vector3 worldPos, float maxDist = 60f)
        {
            if (RoadNames == null || RoadNames.Length == 0) return null;
            int nid = FindNode3D(worldPos, maxDist, false);
            if (nid < 0) return null;
            var links = Nodes[nid].Links;
            for (int i = 0; i < links.Count; i++)
            {
                int idx = links[i].NameIdx;
                if (idx > 0 && idx < RoadNames.Length && !string.IsNullOrEmpty(RoadNames[idx]))
                    return RoadNames[idx];
            }
            return null;
        }

        // ── 二叉最小堆 3D A* 最短路 ─────────────────────────────

        private float[] _gScore;
        private float[] _fScore;
        private int[] _cameFrom;
        private bool[] _closed;

        private float[] _heapF = new float[256];
        private int[] _heapNode = new int[256];
        private int _heapCount;

        private void HeapPush(float f, int node)
        {
            if (_heapCount >= _heapF.Length)
            {
                int newCap = _heapF.Length * 2;
                Array.Resize(ref _heapF, newCap);
                Array.Resize(ref _heapNode, newCap);
            }
            int i = _heapCount++;
            while (i > 0)
            {
                int parent = (i - 1) >> 1;
                if (f >= _heapF[parent]) break;
                _heapF[i] = _heapF[parent];
                _heapNode[i] = _heapNode[parent];
                i = parent;
            }
            _heapF[i] = f;
            _heapNode[i] = node;
        }

        private int HeapPop()
        {
            int top = _heapNode[0];
            int lastIdx = --_heapCount;
            if (lastIdx > 0)
            {
                float f = _heapF[lastIdx];
                int node = _heapNode[lastIdx];
                int i = 0;
                int half = lastIdx >> 1;
                while (i < half)
                {
                    int left = (i << 1) + 1;
                    int right = left + 1;
                    int smallest = (right < lastIdx && _heapF[right] < _heapF[left]) ? right : left;
                    if (f <= _heapF[smallest]) break;
                    _heapF[i] = _heapF[smallest];
                    _heapNode[i] = _heapNode[smallest];
                    i = smallest;
                }
                _heapF[i] = f;
                _heapNode[i] = node;
            }
            return top;
        }

        public List<int> FindPath(int start, int goal)
        {
            if (start < 0 || goal < 0 || start >= Nodes.Count || goal >= Nodes.Count) return new List<int>();
            if (start == goal) return new List<int> { start };
            if (Nodes.Count == 0) return new List<int>();

            int count = Nodes.Count;
            if (_gScore == null || _gScore.Length != count)
            {
                _gScore = new float[count];
                _fScore = new float[count];
                _cameFrom = new int[count];
                _closed = new bool[count];
            }
            for (int i = 0; i < count; i++)
            {
                _gScore[i] = float.PositiveInfinity;
                _fScore[i] = float.PositiveInfinity;
                _cameFrom[i] = -1;
                _closed[i] = false;
            }

            _heapCount = 0;
            Vector3 goalPos = Nodes[goal].Pos3D;
            _gScore[start] = 0f;
            float h0 = Vector3.Distance(Nodes[start].Pos3D, goalPos);
            _fScore[start] = h0;
            HeapPush(h0, start);

            while (_heapCount > 0)
            {
                int cur = HeapPop();
                if (_closed[cur]) continue;

                if (cur == goal)
                {
                    var path = new List<int>();
                    int n = goal;
                    while (n >= 0) { path.Add(n); n = _cameFrom[n]; }
                    path.Reverse();
                    return path;
                }

                _closed[cur] = true;
                var curNode = Nodes[cur];
                var links = curNode.Links;
                for (int k = 0; k < links.Count; k++)
                {
                    var lk = links[k];
                    int nb = lk.To;
                    if (_closed[nb] || _blocked.Contains(nb)) continue;

                    float step = Vector3.Distance(curNode.Pos3D, Nodes[nb].Pos3D) * lk.CostScale;
                    if (Nodes[nb].OnBridge || curNode.OnBridge) step *= 1.25f;

                    float tentative = _gScore[cur] + step;
                    if (tentative < _gScore[nb])
                    {
                        _cameFrom[nb] = cur;
                        _gScore[nb] = tentative;
                        float f = tentative + Vector3.Distance(Nodes[nb].Pos3D, goalPos);
                        _fScore[nb] = f;
                        HeapPush(f, nb);
                    }
                }
            }
            return new List<int>();
        }
    }
}

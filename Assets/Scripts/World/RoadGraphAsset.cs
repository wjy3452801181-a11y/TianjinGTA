using System;
using UnityEngine;

namespace TianjinGTA
{
    /// <summary>
    /// 持久化的三维分层路网资产（由离线 Python OSM 3D 管线导出并经编辑器烘焙生成）。
    /// 运行时直接反序列化成 RoadGraph，毫秒级就绪，完整保留高架、双层金钢桥与地下隧道分层拓扑。
    /// </summary>
    public class RoadGraphAsset : ScriptableObject
    {
        public float MapHalfExtent = 1875f;
        public float WaterLevel = -2.5f;
        public string[] RoadNames = Array.Empty<string>();
        public OsmNodeDto[] Nodes = Array.Empty<OsmNodeDto>();
        public OsmEdgeDto[] Edges = Array.Empty<OsmEdgeDto>();
        public OsmBridgeDto[] Bridges = Array.Empty<OsmBridgeDto>();
        public OsmLandmarkDto[] Landmarks = Array.Empty<OsmLandmarkDto>();
    }
}

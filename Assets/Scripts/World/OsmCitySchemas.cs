using System;

namespace TianjinGTA
{
    [Serializable]
    public class OsmNodeDto
    {
        public int id;
        public float x;
        public float y;
        public float z;
        public int layer;
        public bool onBridge;
        public bool inTunnel;
        public int bridgeId = -1;
    }

    [Serializable]
    public class OsmEdgeDto
    {
        public int a;
        public int b;
        public float width;
        public int layer;
        public bool oneway;
        public bool isBridge;
        public bool isTunnel;
        public string roadClass;
        public int nameIdx;
    }

    [Serializable]
    public class OsmBridgeDto
    {
        public int id;
        public string name;
        public string baseName;
        public int layer;
        public float centerX;
        public float centerY;
        public float centerZ;
        public float acrossX;
        public float acrossZ;
        public float width;
        public float span;
        public bool goodForRoadblock;
        public int[] roadblockNodeIds;
    }

    [Serializable]
    public class OsmLandmarkDto
    {
        public string id;
        public string name;
        public string kind;
        public float x;
        public float y;
        public float z;
        public float height;
        public float radius;
    }

    [Serializable]
    public class OsmChunkEntryDto
    {
        public int tx;
        public int tz;
        public string file;
        public int buildingCount;
        public int roadCount;
    }

    [Serializable]
    public class OsmManifestDto
    {
        public string version;
        public float originLat;
        public float originLon;
        public float mapHalfExtent;
        public float chunkSize;
        public int tileMin;
        public int tileMax;
        public float waterLevel;
        public string[] roadNames;
        public OsmNodeDto[] nodes;
        public OsmEdgeDto[] edges;
        public OsmBridgeDto[] bridges;
        public OsmLandmarkDto[] landmarks;
        public OsmChunkEntryDto[] chunks;
    }

    [Serializable]
    public class OsmChunkRoadDto
    {
        public string name;
        public string roadClass;
        public float width;
        public int layer;
        public bool oneway;
        public bool isBridge;
        public bool isTunnel;
        public float[] pointsXYZ;
    }

    [Serializable]
    public class OsmChunkBuildingDto
    {
        public float baseY;
        public float height;
        public int style;
        public string name;
        public float[] vertsXZ;
        public int[] roofTris;
    }

    [Serializable]
    public class OsmChunkDto
    {
        public int tx;
        public int tz;
        public float centerX;
        public float centerZ;
        public float size;
        public float[] groundRects;
        public float[] waterRects;
        public float[] embankmentSegs;
        public float[] trenchSegs;
        public OsmChunkRoadDto[] roads;
        public OsmChunkBuildingDto[] buildings;
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace TianjinGTA.EditorTools
{
    /// <summary>
    /// 天津海河九桥 3.75km × 3.75km 城市静态环境烘焙器：
    /// 从离线 Python 管线导出的分块数据生成合批视觉网格、碰撞网格（每 5 个区块分包保存，单文件 < 10 MB）、
    /// 6 套风貌区 PBR 贴图、九桥装饰结构与昼夜环境配置。动态玩法对象统一由运行时 GameBootstrap 创建。
    /// </summary>
    public static class OsmSceneBuilder
    {
        private const string DataRoot = "Assets/CityData/HaiheCore";
        private const string ManifestPath = DataRoot + "/city_manifest.json";
        private const string GraphAssetPath = DataRoot + "/HaiheRoadGraph.asset";
        private const string BakedMeshDir = DataRoot + "/BakedMeshes";
        private const string MatDir = "Assets/Materials/OSM";
        private const string VolumeProfilePath = "Assets/Settings/TianjinVolumeProfile.asset";
        private const string ScenePath = "Assets/Scenes/HaiheOSM.unity";

        private static readonly string[] MatSlotOrder =
        {
            "Ground", "Asphalt", "AsphaltOneWay", "BridgeDeck", "Concrete", "TunnelGlow",
            "Storefront", "Bld_Roof", "RoofTileRed", "RoofTileGrey", "SkylineCrown",
            "Bld_0", "Bld_1", "Bld_2", "Bld_3", "Bld_4", "Bld_5"
        };

        [MenuItem("TianjinGTA/1. 烘焙海河九桥 3.75km 3D 场景 (Build HaiheOSM)")]
        public static void BuildHaiheOsmScene()
        {
            Debug.Log("[OsmSceneBuilder] 开始烘焙天津 3.75km 三维城市场景…");
            try
            {
                if (!File.Exists(ManifestPath))
                    throw new FileNotFoundException("未找到预处理清单，请先运行 Tools/osm_pipeline/build_city_data.py", ManifestPath);

                UrpSetup.EnsureUrpConfigured();
                EnsureDirectories();

                var manifest = JsonUtility.FromJson<OsmManifestDto>(File.ReadAllText(ManifestPath));
                var graphAsset = SaveRoadGraphAsset(manifest);
                var materials = BuildPaletteMaterials();

                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var sunLight = ConfigureEnvironmentAndLighting();
                var globalVolume = CreateOrUpdateGlobalVolume();

                var cityRoot = new GameObject("City_HaiheOSM").transform;
                var chunksRoot = new GameObject("Chunks").transform;
                chunksRoot.SetParent(cityRoot, false);
                var waterRoot = new GameObject("Water").transform;
                waterRoot.SetParent(cityRoot, false);
                var landmarksRoot = new GameObject("Landmarks").transform;
                landmarksRoot.SetParent(cityRoot, false);

                var embankmentSegs = new List<Vector4>(4096);
                int totalChunksBuilt = BuildAllChunks(manifest, materials, chunksRoot, waterRoot, embankmentSegs);
                BuildIconicLandmarkAccents(manifest, materials, landmarksRoot);

                string iconicMeshPath = $"{BakedMeshDir}/IconicBridgesBatch.asset";
                if (File.Exists(iconicMeshPath)) AssetDatabase.DeleteAsset(iconicMeshPath);
                var iconicAnchor = new Mesh { name = "IconicBridgesAnchor" };
                AssetDatabase.CreateAsset(iconicAnchor, iconicMeshPath);
                IconicBridgeBuilder.BuildAll(manifest, embankmentSegs, materials, landmarksRoot, iconicAnchor);

                SetupGameplayObjects(graphAsset, sunLight, globalVolume, materials);

                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, ScenePath);
                UpdateBuildSettingsScenes();

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();

                Debug.Log($"[OsmSceneBuilder] 完成！区块 {totalChunksBuilt} 个，3D 路网节点 {manifest.nodes.Length} 个，桥梁 {manifest.bridges.Length} 座 -> {ScenePath}");
                if (Application.isBatchMode) EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError("[OsmSceneBuilder] 构建失败: " + e);
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }

        private static void EnsureDirectories()
        {
            Directory.CreateDirectory("Assets/Scenes");
            Directory.CreateDirectory("Assets/Settings");
            Directory.CreateDirectory(MatDir);
            Directory.CreateDirectory(BakedMeshDir);
        }

        private static RoadGraphAsset SaveRoadGraphAsset(OsmManifestDto mf)
        {
            var asset = AssetDatabase.LoadAssetAtPath<RoadGraphAsset>(GraphAssetPath);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<RoadGraphAsset>();
                AssetDatabase.CreateAsset(asset, GraphAssetPath);
            }
            asset.MapHalfExtent = mf.mapHalfExtent;
            asset.WaterLevel = mf.waterLevel;
            asset.RoadNames = mf.roadNames ?? Array.Empty<string>();
            asset.Nodes = mf.nodes ?? Array.Empty<OsmNodeDto>();
            asset.Edges = mf.edges ?? Array.Empty<OsmEdgeDto>();
            asset.Bridges = mf.bridges ?? Array.Empty<OsmBridgeDto>();
            asset.Landmarks = mf.landmarks ?? Array.Empty<OsmLandmarkDto>();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static Dictionary<string, Material> BuildPaletteMaterials()
        {
            var dict = new Dictionary<string, Material>();
            Material Make(string key, Color col, float smooth = 0.18f, bool emissive = false, Color em = default, float metallic = 0f)
            {
                string path = $"{MatDir}/{key}.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null)
                {
                    m = MaterialHelper.CreateLitMaterial(key, col, smooth, emissive, em, metallic);
                    AssetDatabase.CreateAsset(m, path);
                }
                else
                {
                    MaterialHelper.ApplyLitProperties(m, col, smooth, emissive, em, metallic);
                    EditorUtility.SetDirty(m);
                }
                dict[key] = m;
                return m;
            }

            Make("Ground",        new Color(0.28f, 0.29f, 0.30f), 0.12f);
            Make("Water",         new Color(0.08f, 0.25f, 0.38f), 0.86f, false, default, 0.15f);
            Make("Asphalt",       new Color(0.96f, 0.96f, 0.98f), 0.24f);
            Make("AsphaltOneWay", new Color(0.96f, 0.96f, 0.98f), 0.24f);
            Make("BridgeDeck",    new Color(1.00f, 0.99f, 0.98f), 0.28f);
            Make("Concrete",      new Color(0.56f, 0.55f, 0.52f), 0.18f);
            Make("TunnelGlow",    new Color(1.00f, 0.82f, 0.42f), 0.50f, true, new Color(1.8f, 1.35f, 0.55f));

            // 精细建筑专属材质槽（底商、平屋顶、红瓦坡顶、灰瓦坡顶、超高层霓虹顶冠）
            Make("Storefront",    Color.white, 1.0f, true, new Color(0.18f, 0.16f, 0.14f));
            Make("Bld_Roof",      Color.white, 0.16f);
            Make("RoofTileRed",   Color.white, 0.28f);
            Make("RoofTileGrey",  Color.white, 0.24f);
            Make("SkylineCrown",  new Color(0.75f, 0.92f, 1.00f), 0.70f, true, new Color(0.20f, 0.35f, 0.48f));

            // 6 套天津风貌区独立 512px PBR 材质（纹理本身已带准确色板、法线凹凸与玻璃光滑度）
            for (int i = 0; i <= 5; i++)
                Make($"Bld_{i}", Color.white, 1.0f);

            Make("EyeGold",       new Color(0.96f, 0.58f, 0.16f), 0.45f, true, new Color(0.55f, 0.28f, 0.06f), 0.45f);
            Make("ClockGold",     new Color(0.88f, 0.68f, 0.18f), 0.62f, false, default, 0.72f);

            IconicBridgeBuilder.EnsureBridgeMaterials(dict, MatDir);
            ProceduralTextureBaker.BakeAndAssignTextures(dict);
            return dict;
        }

        private static Light ConfigureEnvironmentAndLighting()
        {
            var sunGo = new GameObject("Sun");
            var light = sunGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1.0f, 0.95f, 0.86f);
            light.intensity = 1.36f;
            light.shadows = LightShadows.Soft;
            sunGo.transform.rotation = Quaternion.Euler(44f, -128f, 0f);

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.60f, 0.68f, 0.80f);
            RenderSettings.ambientEquatorColor = new Color(0.48f, 0.47f, 0.45f);
            RenderSettings.ambientGroundColor = new Color(0.25f, 0.24f, 0.22f);
            RenderSettings.ambientIntensity = 1.0f;

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.60f, 0.69f, 0.82f);
            RenderSettings.fogStartDistance = 1350f;
            RenderSettings.fogEndDistance = 3900f;
            return light;
        }

        private static Volume CreateOrUpdateGlobalVolume()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, VolumeProfilePath);
            }

            if (!profile.TryGet<Bloom>(out var bloom))
                bloom = profile.Add<Bloom>(true);
            bloom.threshold.overrideState = true;
            bloom.threshold.value = 0.92f;
            bloom.intensity.overrideState = true;
            bloom.intensity.value = 0.35f;
            bloom.scatter.overrideState = true;
            bloom.scatter.value = 0.65f;

            if (!profile.TryGet<Tonemapping>(out var tone))
                tone = profile.Add<Tonemapping>(true);
            tone.mode.overrideState = true;
            tone.mode.value = TonemappingMode.ACES;

            if (!profile.TryGet<Vignette>(out var vig))
                vig = profile.Add<Vignette>(true);
            vig.intensity.overrideState = true;
            vig.intensity.value = 0.18f;
            vig.smoothness.overrideState = true;
            vig.smoothness.value = 0.45f;

            EditorUtility.SetDirty(profile);

            var volGo = new GameObject("GlobalVolume");
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 1f;
            vol.sharedProfile = profile;
            return vol;
        }

        // ── 分块网格构建与持久化 ──────────────────────────────────

        private class ChunkMeshAccumulator
        {
            public readonly List<Vector3> VisVerts = new List<Vector3>(8192);
            public readonly List<Vector2> VisUvs = new List<Vector2>(8192);
            public readonly Dictionary<string, List<int>> SubTris = new Dictionary<string, List<int>>();

            public readonly List<Vector3> ColVerts = new List<Vector3>(4096);
            public readonly List<int> ColTris = new List<int>(8192);

            public ChunkMeshAccumulator()
            {
                foreach (var k in MatSlotOrder) SubTris[k] = new List<int>();
            }

            public void AddQuad(string matKey, Vector3 bl, Vector3 br, Vector3 tr, Vector3 tl, bool collide)
            {
                AddQuadUV(matKey, bl, br, tr, tl,
                    new Vector2(0f, 0f), new Vector2(1f, 0f),
                    new Vector2(1f, 1f), new Vector2(0f, 1f), collide);
            }

            public void AddQuadUV(string matKey, Vector3 bl, Vector3 br, Vector3 tr, Vector3 tl,
                                  Vector2 uvBl, Vector2 uvBr, Vector2 uvTr, Vector2 uvTl, bool collide)
            {
                var tris = SubTris[matKey];
                int i0 = VisVerts.Count;
                VisVerts.Add(bl); VisVerts.Add(br); VisVerts.Add(tr); VisVerts.Add(tl);
                VisUvs.Add(uvBl); VisUvs.Add(uvBr); VisUvs.Add(uvTr); VisUvs.Add(uvTl);
                tris.Add(i0); tris.Add(i0 + 3); tris.Add(i0 + 2);
                tris.Add(i0); tris.Add(i0 + 2); tris.Add(i0 + 1);

                if (collide)
                {
                    int c0 = ColVerts.Count;
                    ColVerts.Add(bl); ColVerts.Add(br); ColVerts.Add(tr); ColVerts.Add(tl);
                    ColTris.Add(c0); ColTris.Add(c0 + 3); ColTris.Add(c0 + 2);
                    ColTris.Add(c0); ColTris.Add(c0 + 2); ColTris.Add(c0 + 1);
                }
            }

            public void AddTriOutward(string matKey, Vector3 p0, Vector3 p1, Vector3 p2,
                                      Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector3 outwardHint)
            {
                var tris = SubTris[matKey];
                Vector3 n = Vector3.Cross(p1 - p0, p2 - p0);
                bool flip = Vector3.Dot(n, outwardHint) < 0f;
                int i0 = VisVerts.Count;
                VisVerts.Add(p0); VisVerts.Add(p1); VisVerts.Add(p2);
                VisUvs.Add(uv0); VisUvs.Add(uv1); VisUvs.Add(uv2);
                if (!flip) { tris.Add(i0); tris.Add(i0 + 1); tris.Add(i0 + 2); }
                else { tris.Add(i0); tris.Add(i0 + 2); tris.Add(i0 + 1); }
            }

            public void AddVisBox(string matKey, Vector3 center, Vector3 size)
            {
                float hx = size.x * 0.5f, hy = size.y * 0.5f, hz = size.z * 0.5f;
                Vector3 nnn = center + new Vector3(-hx, -hy, -hz);
                Vector3 pnn = center + new Vector3( hx, -hy, -hz);
                Vector3 pnp = center + new Vector3( hx, -hy,  hz);
                Vector3 nnp = center + new Vector3(-hx, -hy,  hz);
                Vector3 npn = center + new Vector3(-hx,  hy, -hz);
                Vector3 ppn = center + new Vector3( hx,  hy, -hz);
                Vector3 ppp = center + new Vector3( hx,  hy,  hz);
                Vector3 npp = center + new Vector3(-hx,  hy,  hz);

                // 外法线朝向全校验的 6 面盒体（屋顶机房/空调机组/摩天楼退台/塔尖）
                AddQuad(matKey, nnn, pnn, ppn, npn, false); // -Z
                AddQuad(matKey, pnp, nnp, npp, ppp, false); // +Z
                AddQuad(matKey, nnp, nnn, npn, npp, false); // -X
                AddQuad(matKey, pnn, pnp, ppp, ppn, false); // +X
                AddQuad(matKey, npn, ppn, ppp, npp, false); // +Y
            }

            public void AddDoubleSidedWall(string matKey, Vector3 a0, Vector3 b0, Vector3 b1, Vector3 a1, bool collide)
            {
                AddQuad(matKey, a0, b0, b1, a1, collide);
                AddQuad(matKey, b0, a0, a1, b1, collide);
            }
        }

        private static int BuildAllChunks(OsmManifestDto mf, Dictionary<string, Material> mats,
                                          Transform chunksRoot, Transform waterRoot, List<Vector4> outEmbankmentSegs)
        {
            // 清理旧的烘焙网格资产（包括早期按整行打包的超大 ChunkRow_*.asset 与孤立 .meta）
            if (Directory.Exists(BakedMeshDir))
            {
                foreach (string oldFile in Directory.GetFiles(BakedMeshDir))
                {
                    if (oldFile.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                    string norm = oldFile.Replace('\\', '/');
                    if (!AssetDatabase.DeleteAsset(norm) && File.Exists(oldFile))
                        File.Delete(oldFile);
                }
                foreach (string orphanMeta in Directory.GetFiles(BakedMeshDir, "*.meta"))
                {
                    string assetFile = orphanMeta.Substring(0, orphanMeta.Length - 5);
                    if (!File.Exists(assetFile)) File.Delete(orphanMeta);
                }
            }

            // 南部五大道/滨江道核心街区建筑密度高，按单区块分包，其余按 3 区块分包，保证全仓无 > 10 MB 单文件
            var packContainers = new Dictionary<(int tz, int grp), UnityEngine.Object>();
            UnityEngine.Object GetPackContainer(int tx, int tz)
            {
                int packSize = tz <= -6 ? 1 : 3;
                int grp = Mathf.Max(0, (tx - mf.tileMin) / packSize);
                var key = (tz, grp);
                if (!packContainers.TryGetValue(key, out var container))
                {
                    string packPath = $"{BakedMeshDir}/ChunkPack_{tz}_{grp}.asset";
                    var anchor = new Mesh { name = $"PackAnchor_{tz}_{grp}" };
                    AssetDatabase.CreateAsset(anchor, packPath);
                    container = anchor;
                    packContainers[key] = container;
                }
                return container;
            }

            var waterVerts = new List<Vector3>(4096);
            var waterUvs = new List<Vector2>(4096);
            var waterTris = new List<int>(8192);

            int built = 0;
            foreach (var ce in mf.chunks)
            {
                string chunkJsonPath = Path.Combine(DataRoot, ce.file);
                if (!File.Exists(chunkJsonPath)) continue;
                var chunk = JsonUtility.FromJson<OsmChunkDto>(File.ReadAllText(chunkJsonPath));
                var acc = new ChunkMeshAccumulator();

                if (chunk.groundRects != null)
                {
                    for (int i = 0; i <= chunk.groundRects.Length - 4; i += 4)
                    {
                        float x0 = chunk.groundRects[i], z0 = chunk.groundRects[i + 1];
                        float x1 = chunk.groundRects[i + 2], z1 = chunk.groundRects[i + 3];
                        acc.AddQuad("Ground",
                            new Vector3(x0, 0f, z0), new Vector3(x1, 0f, z0),
                            new Vector3(x1, 0f, z1), new Vector3(x0, 0f, z1), true);
                    }
                }

                if (chunk.waterRects != null)
                {
                    float wy = mf.waterLevel;
                    for (int i = 0; i <= chunk.waterRects.Length - 4; i += 4)
                    {
                        float x0 = chunk.waterRects[i], z0 = chunk.waterRects[i + 1];
                        float x1 = chunk.waterRects[i + 2], z1 = chunk.waterRects[i + 3];
                        int w0 = waterVerts.Count;
                        waterVerts.Add(new Vector3(x0, wy, z0));
                        waterVerts.Add(new Vector3(x1, wy, z0));
                        waterVerts.Add(new Vector3(x1, wy, z1));
                        waterVerts.Add(new Vector3(x0, wy, z1));
                        waterUvs.Add(Vector2.zero); waterUvs.Add(Vector2.right);
                        waterUvs.Add(Vector2.one);  waterUvs.Add(Vector2.up);
                        waterTris.Add(w0); waterTris.Add(w0 + 3); waterTris.Add(w0 + 2);
                        waterTris.Add(w0); waterTris.Add(w0 + 2); waterTris.Add(w0 + 1);
                    }
                }

                if (chunk.embankmentSegs != null)
                {
                    float wy = mf.waterLevel - 0.15f;
                    const float promenadeW = 6.8f;
                    for (int i = 0; i <= chunk.embankmentSegs.Length - 4; i += 4)
                    {
                        float ax = chunk.embankmentSegs[i], az = chunk.embankmentSegs[i + 1];
                        float bx = chunk.embankmentSegs[i + 2], bz = chunk.embankmentSegs[i + 3];
                        outEmbankmentSegs?.Add(new Vector4(ax, az, bx, bz));

                        Vector2 segDir = new Vector2(bx - ax, bz - az);
                        if (segDir.sqrMagnitude < 1e-4f) continue;
                        segDir.Normalize();
                        Vector3 landInward = new Vector3(segDir.y, 0f, -segDir.x) * promenadeW;
                        Vector3 ext = new Vector3(segDir.x, 0f, segDir.y) * 0.6f;

                        Vector3 aShore = new Vector3(ax, 0.015f, az) - ext;
                        Vector3 bShore = new Vector3(bx, 0.015f, bz) + ext;
                        Vector3 aLand = aShore + landInward;
                        Vector3 bLand = bShore + landInward;

                        acc.AddQuad("Concrete", aShore, aLand, bLand, bShore, true);
                        acc.AddDoubleSidedWall("Concrete",
                            new Vector3(aShore.x, wy, aShore.z), new Vector3(bShore.x, wy, bShore.z),
                            bShore, aShore, true);
                    }
                }

                if (chunk.trenchSegs != null)
                {
                    for (int i = 0; i <= chunk.trenchSegs.Length - 7; i += 7)
                    {
                        Vector3 a = new Vector3(chunk.trenchSegs[i], chunk.trenchSegs[i + 1], chunk.trenchSegs[i + 2]);
                        Vector3 b = new Vector3(chunk.trenchSegs[i + 3], chunk.trenchSegs[i + 4], chunk.trenchSegs[i + 5]);
                        float halfW = chunk.trenchSegs[i + 6] * 0.5f + 0.35f;
                        Vector2 dir = new Vector2(b.x - a.x, b.z - a.z);
                        if (dir.sqrMagnitude < 1e-4f) continue;
                        dir.Normalize();
                        Vector3 right = new Vector3(dir.y, 0f, -dir.x) * halfW;
                        acc.AddDoubleSidedWall("Concrete",
                            a - right + Vector3.down * 0.2f, b - right + Vector3.down * 0.2f,
                            new Vector3(b.x - right.x, 0.15f, b.z - right.z), new Vector3(a.x - right.x, 0.15f, a.z - right.z), true);
                        acc.AddDoubleSidedWall("Concrete",
                            a + right + Vector3.down * 0.2f, b + right + Vector3.down * 0.2f,
                            new Vector3(b.x + right.x, 0.15f, b.z + right.z), new Vector3(a.x + right.x, 0.15f, a.z + right.z), true);
                    }
                }

                if (chunk.roads != null)
                {
                    for (int r = 0; r < chunk.roads.Length; r++)
                        AppendRoadRibbon3D(acc, chunk.roads[r], mf.waterLevel);
                }

                if (chunk.buildings != null)
                {
                    for (int b = 0; b < chunk.buildings.Length; b++)
                        AppendBuilding3D(acc, chunk.buildings[b]);
                }

                if (acc.VisVerts.Count == 0) continue;

                var go = new GameObject($"Chunk_{chunk.tx}_{chunk.tz}");
                go.transform.SetParent(chunksRoot, false);
                go.isStatic = true;

                var activeMats = new List<Material>();
                var visMesh = new Mesh
                {
                    name = $"Vis_{chunk.tx}_{chunk.tz}",
                    indexFormat = acc.VisVerts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
                };
                visMesh.SetVertices(acc.VisVerts);
                visMesh.SetUVs(0, acc.VisUvs);

                var nonEmptySubs = new List<List<int>>();
                foreach (string slot in MatSlotOrder)
                {
                    if (acc.SubTris[slot].Count > 0)
                    {
                        nonEmptySubs.Add(acc.SubTris[slot]);
                        activeMats.Add(mats[slot]);
                    }
                }
                visMesh.subMeshCount = nonEmptySubs.Count;
                for (int s = 0; s < nonEmptySubs.Count; s++)
                    visMesh.SetTriangles(nonEmptySubs[s], s);
                visMesh.RecalculateNormals();
                visMesh.RecalculateTangents();
                visMesh.RecalculateBounds();
                UnityEngine.Object packContainer = GetPackContainer(chunk.tx, chunk.tz);
                AssetDatabase.AddObjectToAsset(visMesh, packContainer);

                go.AddComponent<MeshFilter>().sharedMesh = visMesh;
                go.AddComponent<MeshRenderer>().sharedMaterials = activeMats.ToArray();

                if (acc.ColVerts.Count >= 3)
                {
                    var colMesh = new Mesh
                    {
                        name = $"Col_{chunk.tx}_{chunk.tz}",
                        indexFormat = acc.ColVerts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
                    };
                    colMesh.SetVertices(acc.ColVerts);
                    colMesh.SetTriangles(acc.ColTris, 0);
                    // MeshCollider 只依赖顶点与三角面索引，不写入顶点法线以减少约 20% 资产体积
                    colMesh.RecalculateBounds();
                    AssetDatabase.AddObjectToAsset(colMesh, packContainer);
                    go.AddComponent<MeshCollider>().sharedMesh = colMesh;
                }

                built++;
            }

            if (waterVerts.Count > 0)
            {
                var waterMesh = new Mesh
                {
                    name = "HaiheWaterMesh",
                    indexFormat = waterVerts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
                };
                waterMesh.SetVertices(waterVerts);
                waterMesh.SetUVs(0, waterUvs);
                waterMesh.SetTriangles(waterTris, 0);
                waterMesh.RecalculateNormals();
                waterMesh.RecalculateBounds();
                AssetDatabase.CreateAsset(waterMesh, $"{BakedMeshDir}/HaiheWater.asset");

                var wGo = new GameObject("River_Haihe");
                wGo.transform.SetParent(waterRoot, false);
                wGo.isStatic = true;
                wGo.AddComponent<MeshFilter>().sharedMesh = waterMesh;
                wGo.AddComponent<MeshRenderer>().sharedMaterial = mats["Water"];
            }

            return built;
        }

        private static void AppendRoadRibbon3D(ChunkMeshAccumulator acc, OsmChunkRoadDto rd, float waterY)
        {
            if (rd.pointsXYZ == null || rd.pointsXYZ.Length < 6) return;
            int n = rd.pointsXYZ.Length / 3;
            var pts = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                float x = rd.pointsXYZ[i * 3];
                float y = rd.pointsXYZ[i * 3 + 1];
                float z = rd.pointsXYZ[i * 3 + 2];
                if (rd.isBridge) y = Mathf.Abs(y) < 0.03f ? -0.02f : y + 0.06f;
                else if (rd.isTunnel) y = Mathf.Abs(y) < 0.03f ? -0.02f : y;
                else y = 0.035f;
                pts[i] = new Vector3(x, y, z);
            }

            if ((rd.isBridge || rd.isTunnel) && n >= 2)
            {
                if (Mathf.Abs(pts[0].y) > 0.15f)
                    pts[0] -= (pts[1] - pts[0]).normalized * 0.35f;
                if (Mathf.Abs(pts[n - 1].y) > 0.15f)
                    pts[n - 1] += (pts[n - 1] - pts[n - 2]).normalized * 0.35f;
            }

            float halfW = Mathf.Max(3.0f, rd.width * 0.5f);
            var rights = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 rPrev = Vector2.zero, rNext = Vector2.zero;
                if (i > 0)
                {
                    Vector2 d = new Vector2(pts[i].x - pts[i - 1].x, pts[i].z - pts[i - 1].z);
                    if (d.sqrMagnitude > 1e-5f) { d.Normalize(); rPrev = new Vector2(d.y, -d.x); }
                }
                if (i < n - 1)
                {
                    Vector2 d = new Vector2(pts[i + 1].x - pts[i].x, pts[i + 1].z - pts[i].z);
                    if (d.sqrMagnitude > 1e-5f) { d.Normalize(); rNext = new Vector2(d.y, -d.x); }
                }
                Vector2 m = (rPrev + rNext);
                if (m.sqrMagnitude < 1e-5f) m = rNext.sqrMagnitude > 0 ? rNext : (rPrev.sqrMagnitude > 0 ? rPrev : Vector2.right);
                else m.Normalize();
                Vector2 refR = rNext.sqrMagnitude > 0 ? rNext : rPrev;
                float scale = refR.sqrMagnitude > 0 ? Mathf.Clamp(1f / Mathf.Max(0.4f, Vector2.Dot(m, refR)), 1f, 1.65f) : 1f;
                rights[i] = new Vector3(m.x, 0f, m.y) * (halfW * scale);
            }

            string deckMat = rd.isBridge ? "BridgeDeck" : (rd.oneway ? "AsphaltOneWay" : "Asphalt");
            bool collideDeck = rd.isBridge || rd.isTunnel;
            float pierAccum = 18f;
            float lampAccum = 6f;
            float arcLen = 0f;
            const float uvRepeatMeters = 16f;

            for (int i = 0; i < n - 1; i++)
            {
                Vector3 a = pts[i], b = pts[i + 1];
                Vector3 ra = rights[i], rb = rights[i + 1];
                Vector3 al = a - ra, ar = a + ra;
                Vector3 bl = b - rb, br = b + rb;

                float segLen = Vector3.Distance(a, b);
                float v0 = arcLen / uvRepeatMeters;
                float v1 = (arcLen + segLen) / uvRepeatMeters;
                arcLen += segLen;

                acc.AddQuadUV(deckMat, al, ar, br, bl,
                    new Vector2(0f, v0), new Vector2(1f, v0),
                    new Vector2(1f, v1), new Vector2(0f, v1), collideDeck);

                float midY = (a.y + b.y) * 0.5f;

                if (rd.isBridge && midY > 0.45f)
                {
                    Vector3 beamDrop = Vector3.down * 0.75f;
                    acc.AddQuad("Concrete", ar + beamDrop, al + beamDrop, bl + beamDrop, br + beamDrop, false);
                    acc.AddQuad("Concrete", al + beamDrop, al, bl, bl + beamDrop, false);
                    acc.AddQuad("Concrete", br + beamDrop, br, ar, ar + beamDrop, false);

                    if (midY > 1.1f)
                    {
                        Vector3 railH = Vector3.up * 0.95f;
                        if (!rd.oneway)
                            acc.AddDoubleSidedWall("Concrete", al, bl, bl + railH, al + railH, true);
                        acc.AddDoubleSidedWall("Concrete", ar, br, br + railH, ar + railH, true);
                    }

                    pierAccum += segLen;
                    if (rd.layer == 1 && midY > 3.2f && pierAccum >= 44f)
                    {
                        pierAccum = 0f;
                        Vector3 mid = (a + b) * 0.5f;
                        AppendPierBox(acc, mid, waterY - 0.2f, mid.y - 0.7f, 1.4f);
                    }
                }
                else if (rd.isTunnel && midY < -0.45f)
                {
                    Vector3 wallH = Vector3.up * 3.9f;
                    acc.AddDoubleSidedWall("Concrete", al, bl, bl + wallH, al + wallH, true);
                    acc.AddDoubleSidedWall("Concrete", ar, br, br + wallH, ar + wallH, true);

                    if (midY <= -3.5f)
                    {
                        acc.AddQuad("Concrete", ar + wallH, al + wallH, bl + wallH, br + wallH, true);
                        lampAccum += segLen;
                        if (lampAccum >= 18f)
                        {
                            lampAccum = 0f;
                            Vector3 mid = (a + b) * 0.5f + Vector3.up * 3.82f;
                            Vector3 fwd = (b - a).normalized * 1.6f;
                            Vector3 side = ((ra + rb) * 0.5f).normalized * 0.45f;
                            acc.AddQuad("TunnelGlow", mid - fwd + side, mid - fwd - side, mid + fwd - side, mid + fwd + side, false);
                        }
                    }
                }
            }
        }

        private static void AppendPierBox(ChunkMeshAccumulator acc, Vector3 topCenter, float yBottom, float yTop, float halfR)
        {
            if (yTop <= yBottom + 0.3f) return;
            Vector3 p0 = new Vector3(topCenter.x - halfR, yBottom, topCenter.z - halfR);
            Vector3 p1 = new Vector3(topCenter.x + halfR, yBottom, topCenter.z - halfR);
            Vector3 p2 = new Vector3(topCenter.x + halfR, yBottom, topCenter.z + halfR);
            Vector3 p3 = new Vector3(topCenter.x - halfR, yBottom, topCenter.z + halfR);
            float h = yTop - yBottom;
            Vector3 up = Vector3.up * h;
            acc.AddQuad("Concrete", p0, p1, p1 + up, p0 + up, false);
            acc.AddQuad("Concrete", p1, p2, p2 + up, p1 + up, false);
            acc.AddQuad("Concrete", p2, p3, p3 + up, p2 + up, false);
            acc.AddQuad("Concrete", p3, p0, p0 + up, p3 + up, false);
        }

        // ── 高精细建筑三维立面、底商、挑檐、坡屋顶与屋顶设施生成 ─────

        private static void AppendBuilding3D(ChunkMeshAccumulator acc, OsmChunkBuildingDto b)
        {
            if (b.vertsXZ == null || b.vertsXZ.Length < 6 || b.roofTris == null || b.roofTris.Length < 3) return;
            int n = b.vertsXZ.Length / 2;
            int style = Mathf.Clamp(b.style, 0, 5);
            string matKey = $"Bld_{style}";
            float y0 = b.baseY;
            float y1 = Mathf.Max(y0 + 3.2f, b.height);
            float totalH = y1 - y0;
            bool collide = true;

            // 计算轮廓质心、包络半径与内切安全半径（用于坡屋顶、屋顶机房与摩天楼退台塔尖）
            float cx = 0f, cz = 0f;
            for (int i = 0; i < n; i++)
            {
                cx += b.vertsXZ[i * 2];
                cz += b.vertsXZ[i * 2 + 1];
            }
            cx /= n; cz /= n;

            float maxR = 0f;
            float minEdgeDist = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                Vector2 pi = new Vector2(b.vertsXZ[i * 2], b.vertsXZ[i * 2 + 1]);
                Vector2 pj = new Vector2(b.vertsXZ[j * 2], b.vertsXZ[j * 2 + 1]);
                float r = Vector2.Distance(pi, new Vector2(cx, cz));
                if (r > maxR) maxR = r;
                float dEdge = PointToSegDist(new Vector2(cx, cz), pi, pj);
                if (dEdge < minEdgeDist) minEdgeDist = dEdge;
            }
            bool centroidInside = PointInPolygon(cx, cz, b.vertsXZ, n);

            // 是否切分首层临街商业底商 (4.2m 高) + 3D 挑檐腰线
            bool hasStorefront = (y0 < 0.5f && totalH >= 7.8f);
            float podiumY = hasStorefront ? Mathf.Min(y0 + 4.2f, y1 - 2.6f) : y0;

            // 是否构建 3D 意式红瓦/古文化街灰瓦坡屋顶（适用于意式风情区、古文化街及部分欧式洋楼低矮建筑）
            bool hasPitchedRoof = centroidInside && n <= 16 && maxR < 25f && minEdgeDist > 2.4f
                               && totalH <= 21f && (style == 0 || style == 1 || (style == 4 && totalH <= 14f));
            bool hasParapet = !hasPitchedRoof && totalH >= 8.5f;
            bool hasSkylineCrown = !hasPitchedRoof && totalH >= 56f;

            // 1) 外立面墙体 + 首层底商 + 3D 挑檐腰线 + 顶冠挑檐与女儿墙
            float perimU = 0f;
            float upperH = y1 - podiumY;
            float upperTileV = upperH / 12f; // 每 12m 对应 4 层楼 (3m/层)

            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                float ax = b.vertsXZ[i * 2], az = b.vertsXZ[i * 2 + 1];
                float bx = b.vertsXZ[j * 2], bz = b.vertsXZ[j * 2 + 1];
                Vector2 edgeDir = new Vector2(bx - ax, bz - az);
                float segW = edgeDir.magnitude;
                if (segW < 0.05f) continue;
                edgeDir /= segW;
                Vector3 outN = new Vector3(edgeDir.y, 0f, -edgeDir.x); // CCW 外法线
                Vector3 ext = new Vector3(edgeDir.x, 0f, edgeDir.y);

                if (hasStorefront)
                {
                    // 首层商业底商（8 间 24m 循环差异化橱窗、银行石门与津门招牌）
                    float su0 = perimU / 24f;
                    float su1 = (perimU + segW) / 24f;
                    acc.AddQuadUV("Storefront",
                        new Vector3(ax, y0, az), new Vector3(bx, y0, bz),
                        new Vector3(bx, podiumY, bz), new Vector3(ax, podiumY, az),
                        new Vector2(su0, 0f), new Vector2(su1, 0f),
                        new Vector2(su1, 1f), new Vector2(su0, 1f), collide);

                    // 首层与二层之间 3D 外挑门头雨棚/腰线挑檐（在街景驾驶视角极大增强建筑立体感）
                    AppendEdgeCorniceLedge(acc, "Concrete", ax, az, bx, bz, outN, ext, podiumY - 0.16f, podiumY + 0.22f, 0.44f);
                }

                // 主体楼层立面（使用各自风貌区 512px PBR 材质）
                float u0 = perimU / 14f;
                float u1 = (perimU + segW) / 14f;
                acc.AddQuadUV(matKey,
                    new Vector3(ax, podiumY, az), new Vector3(bx, podiumY, bz),
                    new Vector3(bx, y1, bz), new Vector3(ax, y1, az),
                    new Vector2(u0, 0f), new Vector2(u1, 0f),
                    new Vector2(u1, upperTileV), new Vector2(u0, upperTileV), collide);

                // 顶部女儿墙与外挑顶冠檐口
                if (hasParapet)
                {
                    AppendEdgeCorniceLedge(acc, "Concrete", ax, az, bx, bz, outN, ext, y1 - 0.18f, y1 + 0.34f, 0.42f);
                    // 抬高女儿墙外侧/内侧立面（防锐利盒边）
                    Vector3 pA0 = new Vector3(ax, y1 + 0.34f, az);
                    Vector3 pB0 = new Vector3(bx, y1 + 0.34f, bz);
                    Vector3 pB1 = new Vector3(bx, y1 + 0.92f, bz);
                    Vector3 pA1 = new Vector3(ax, y1 + 0.92f, az);
                    acc.AddDoubleSidedWall("Concrete", pA0, pB0, pB1, pA1, false);

                    // 高层摩天楼顶部环绕霓虹灯冠（夜景海河天际线视觉核心）
                    if (hasSkylineCrown)
                        AppendEdgeCorniceLedge(acc, "SkylineCrown", ax, az, bx, bz, outN, ext, y1 + 0.55f, y1 + 1.05f, 0.56f);
                }
                else if (hasPitchedRoof)
                {
                    // 坡屋顶出挑屋檐板
                    AppendEdgeCorniceLedge(acc, "Concrete", ax, az, bx, bz, outN, ext, y1 - 0.15f, y1 + 0.18f, 0.55f);
                }

                perimU += segW;
            }

            // 2) 屋顶几何：3D 瓦片坡屋顶 OR 平屋顶防水卷材 + 屋顶机械间/空调机组/摩天楼退台与塔尖
            if (hasPitchedRoof)
            {
                string tileMat = (style == 0) ? "RoofTileGrey" : "RoofTileRed";
                float pitchH = Mathf.Clamp(minEdgeDist * 0.42f, 2.2f, 4.8f);
                Vector3 apex = new Vector3(cx, y1 + pitchH, cz);

                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    Vector2 pi = new Vector2(b.vertsXZ[i * 2], b.vertsXZ[i * 2 + 1]);
                    Vector2 pj = new Vector2(b.vertsXZ[j * 2], b.vertsXZ[j * 2 + 1]);
                    Vector2 edge = pj - pi;
                    float segW = edge.magnitude;
                    if (segW < 0.05f) continue;
                    Vector2 out2 = new Vector2(edge.y, -edge.x).normalized * 0.55f;

                    Vector3 eA = new Vector3(pi.x + out2.x, y1 + 0.16f, pi.y + out2.y);
                    Vector3 eB = new Vector3(pj.x + out2.x, y1 + 0.16f, pj.y + out2.y);
                    float slopeLen = Vector3.Distance((eA + eB) * 0.5f, apex);

                    acc.AddTriOutward(tileMat, eA, apex, eB,
                        new Vector2(0f, 0f), new Vector2(segW * 0.14f, slopeLen * 0.25f), new Vector2(segW * 0.28f, 0f),
                        Vector3.up);
                }
                // 仍然保留物理平顶碰撞面以防车/相机穿模
                AddRoofPolygon(acc, "Bld_Roof", b, n, y1, addVisual: false, addCollider: collide);
            }
            else
            {
                AddRoofPolygon(acc, "Bld_Roof", b, n, y1, addVisual: true, addCollider: collide);

                // 在平屋顶有效内切范围内布置 3D 电梯机房、HVAC 冷却机组、超高层退台顶冠与航空信标尖塔
                if (centroidInside && minEdgeDist > 3.6f)
                {
                    float coreR = Mathf.Min(minEdgeDist * 0.62f, 14f);
                    if (totalH >= 56f)
                    {
                        // 超高层/摩天楼：两级退台建筑顶冠 + 顶冠发光带
                        float crownH = Mathf.Clamp(totalH * 0.08f, 5.5f, 16f);
                        acc.AddVisBox(matKey, new Vector3(cx, y1 + crownH * 0.5f, cz), new Vector3(coreR * 1.45f, crownH, coreR * 1.45f));
                        acc.AddVisBox("SkylineCrown", new Vector3(cx, y1 + crownH + 0.35f, cz), new Vector3(coreR * 1.50f, 0.70f, coreR * 1.50f));
                        acc.AddVisBox("Concrete", new Vector3(cx, y1 + crownH + 2.2f, cz), new Vector3(coreR * 0.80f, 3.0f, coreR * 0.80f));

                        if (totalH >= 105f)
                        {
                            // 津塔/超高层通讯尖塔与航空警示信标
                            float spireH = Mathf.Clamp(totalH * 0.14f, 16f, 40f);
                            acc.AddVisBox("Concrete", new Vector3(cx, y1 + crownH + 3.5f + spireH * 0.5f, cz), new Vector3(1.1f, spireH, 1.1f));
                            acc.AddVisBox("SkylineCrown", new Vector3(cx, y1 + crownH + 3.5f + spireH, cz), new Vector3(2.2f, 2.2f, 2.2f));
                        }
                    }
                    else if (totalH >= 13f)
                    {
                        // 中高层建筑：电梯机房 + 屋顶暖通空调冷却机组
                        float phW = Mathf.Clamp(coreR * 0.85f, 2.8f, 6.5f);
                        float phD = Mathf.Clamp(coreR * 0.72f, 2.4f, 5.5f);
                        float phH = Mathf.Clamp(2.8f + (totalH * 0.04f), 2.8f, 4.6f);
                        acc.AddVisBox("Concrete", new Vector3(cx, y1 + phH * 0.5f, cz), new Vector3(phW, phH, phD));
                        acc.AddVisBox("Bld_Roof", new Vector3(cx, y1 + phH + 0.15f, cz), new Vector3(phW + 0.35f, 0.30f, phD + 0.35f));

                        if (minEdgeDist > 6.5f)
                        {
                            // 并列 2 台屋顶空调冷却塔
                            acc.AddVisBox("Bld_2", new Vector3(cx + phW * 0.75f, y1 + 0.95f, cz - phD * 0.35f), new Vector3(1.8f, 1.9f, 1.8f));
                            acc.AddVisBox("Bld_2", new Vector3(cx + phW * 0.75f, y1 + 0.95f, cz + phD * 0.35f), new Vector3(1.8f, 1.9f, 1.8f));
                        }
                    }
                }
            }

            // 3) 骑楼/跨街空中连廊底部封口
            if (y0 > 0.2f)
            {
                var visTris = acc.SubTris["Concrete"];
                int btmVis = acc.VisVerts.Count;
                int btmCol = acc.ColVerts.Count;
                for (int i = 0; i < n; i++)
                {
                    Vector3 btmV = new Vector3(b.vertsXZ[i * 2], y0, b.vertsXZ[i * 2 + 1]);
                    acc.VisVerts.Add(btmV);
                    acc.VisUvs.Add(new Vector2(btmV.x * 0.08f, btmV.z * 0.08f));
                    if (collide) acc.ColVerts.Add(btmV);
                }
                for (int t = 0; t <= b.roofTris.Length - 3; t += 3)
                {
                    int a = b.roofTris[t], bIdx = b.roofTris[t + 1], c = b.roofTris[t + 2];
                    visTris.Add(btmVis + a);
                    visTris.Add(btmVis + bIdx);
                    visTris.Add(btmVis + c);
                    if (collide)
                    {
                        acc.ColTris.Add(btmCol + a);
                        acc.ColTris.Add(btmCol + bIdx);
                        acc.ColTris.Add(btmCol + c);
                    }
                }
            }
        }

        private static void AppendEdgeCorniceLedge(ChunkMeshAccumulator acc, string matKey,
            float ax, float az, float bx, float bz, Vector3 outN, Vector3 ext,
            float yBot, float yTop, float outDist)
        {
            Vector3 aIn = new Vector3(ax, yBot, az);
            Vector3 bIn = new Vector3(bx, yBot, bz);
            Vector3 aOut = aIn + outN * outDist - ext * (outDist * 0.65f);
            Vector3 bOut = bIn + outN * outDist + ext * (outDist * 0.65f);
            Vector3 up = Vector3.up * (yTop - yBot);

            // 外正面、顶面 (+Y)、底面 (-Y)
            acc.AddQuad(matKey, aOut, bOut, bOut + up, aOut + up, false);
            acc.AddQuad(matKey, aOut + up, bOut + up, bIn + up, aIn + up, false);
            acc.AddQuad(matKey, aIn, bIn, bOut, aOut, false);
        }

        private static void AddRoofPolygon(ChunkMeshAccumulator acc, string matKey, OsmChunkBuildingDto b,
                                           int n, float y1, bool addVisual, bool addCollider)
        {
            var visTris = acc.SubTris[matKey];
            int vBase = acc.VisVerts.Count;
            int cBase = acc.ColVerts.Count;
            for (int i = 0; i < n; i++)
            {
                Vector3 topV = new Vector3(b.vertsXZ[i * 2], y1, b.vertsXZ[i * 2 + 1]);
                if (addVisual)
                {
                    acc.VisVerts.Add(topV);
                    acc.VisUvs.Add(new Vector2(topV.x * 0.08f, topV.z * 0.08f));
                }
                if (addCollider) acc.ColVerts.Add(topV);
            }
            for (int t = 0; t <= b.roofTris.Length - 3; t += 3)
            {
                int a = b.roofTris[t], bIdx = b.roofTris[t + 1], c = b.roofTris[t + 2];
                if (addVisual)
                {
                    visTris.Add(vBase + a);
                    visTris.Add(vBase + c);
                    visTris.Add(vBase + bIdx);
                }
                if (addCollider)
                {
                    acc.ColTris.Add(cBase + a);
                    acc.ColTris.Add(cBase + c);
                    acc.ColTris.Add(cBase + bIdx);
                }
            }
        }

        private static bool PointInPolygon(float px, float pz, float[] vertsXZ, int n)
        {
            bool inside = false;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float xi = vertsXZ[i * 2], zi = vertsXZ[i * 2 + 1];
                float xj = vertsXZ[j * 2], zj = vertsXZ[j * 2 + 1];
                bool intersect = ((zi > pz) != (zj > pz)) &&
                                 (px < (xj - xi) * (pz - zi) / ((zj - zi) + 1e-6f) + xi);
                if (intersect) inside = !inside;
            }
            return inside;
        }

        private static float PointToSegDist(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-5f) return Vector2.Distance(p, a);
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
            return Vector2.Distance(p, a + ab * t);
        }

        // ── 标志性地标造型点缀（天津之眼摩天轮 & 世纪钟）──────────

        private static void BuildIconicLandmarkAccents(OsmManifestDto mf, Dictionary<string, Material> mats, Transform root)
        {
            if (mf.landmarks == null) return;
            foreach (var lm in mf.landmarks)
            {
                if (lm.kind == "ferris_wheel")
                    BuildTianjinEyeOnYongleBridge(lm, mf, mats, root);
                else if (lm.kind == "clock_monument")
                    BuildCenturyClock(lm, mats, root);
            }
        }

        private static void BuildTianjinEyeOnYongleBridge(OsmLandmarkDto lm, OsmManifestDto mf,
                                                          Dictionary<string, Material> mats, Transform parent)
        {
            var eyeRoot = new GameObject("Landmark_天津之眼").transform;
            eyeRoot.SetParent(parent, false);
            eyeRoot.position = new Vector3(lm.x, 5.5f, lm.z);

            Vector3 bridgeDir = new Vector3(0.7525f, 0f, 0.6586f).normalized;
            if (mf.bridges != null)
            {
                foreach (var b in mf.bridges)
                    if (b.baseName == "永乐桥")
                    {
                        bridgeDir = new Vector3(b.acrossX, 0f, b.acrossZ).normalized;
                        break;
                    }
            }
            Vector3 axleDir = Vector3.Cross(Vector3.up, bridgeDir).normalized;

            float radius = 54f;
            Vector3 hubPos = eyeRoot.position + Vector3.up * 64f;
            Material gold = mats["EyeGold"];
            Material legMat = mats["Concrete"];

            const int segs = 32;
            for (int i = 0; i < segs; i++)
            {
                float a0 = i / (float)segs * Mathf.PI * 2f;
                float a1 = (i + 1) / (float)segs * Mathf.PI * 2f;
                Vector3 p0 = hubPos + bridgeDir * (Mathf.Cos(a0) * radius) + Vector3.up * (Mathf.Sin(a0) * radius);
                Vector3 p1 = hubPos + bridgeDir * (Mathf.Cos(a1) * radius) + Vector3.up * (Mathf.Sin(a1) * radius);
                Vector3 d = p1 - p0;

                var seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                seg.name = "EyeRim_" + i;
                seg.transform.SetParent(eyeRoot, true);
                seg.transform.position = (p0 + p1) * 0.5f;
                seg.transform.localScale = new Vector3(2.8f, 2.8f, d.magnitude * 1.06f);
                seg.transform.rotation = Quaternion.LookRotation(d.normalized, axleDir);
                seg.GetComponent<MeshRenderer>().sharedMaterial = gold;
                UnityEngine.Object.DestroyImmediate(seg.GetComponent<Collider>());
            }

            for (int i = 0; i < 16; i++)
            {
                float a = i / 16f * Mathf.PI * 2f;
                Vector3 rim = hubPos + bridgeDir * (Mathf.Cos(a) * radius) + Vector3.up * (Mathf.Sin(a) * radius);
                Vector3 d = rim - hubPos;
                var spoke = GameObject.CreatePrimitive(PrimitiveType.Cube);
                spoke.name = "EyeSpoke_" + i;
                spoke.transform.SetParent(eyeRoot, true);
                spoke.transform.position = (hubPos + rim) * 0.5f;
                spoke.transform.localScale = new Vector3(0.95f, 0.95f, d.magnitude);
                spoke.transform.rotation = Quaternion.LookRotation(d.normalized, axleDir);
                spoke.GetComponent<MeshRenderer>().sharedMaterial = gold;
                UnityEngine.Object.DestroyImmediate(spoke.GetComponent<Collider>());
            }

            for (int fb = -1; fb <= 1; fb += 2)
            {
                for (int lr = -1; lr <= 1; lr += 2)
                {
                    Vector3 foot = eyeRoot.position + bridgeDir * (fb * 28f) + axleDir * (lr * 13f);
                    Vector3 top = hubPos + axleDir * (lr * 4.5f);
                    Vector3 lv = top - foot;
                    var leg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    leg.name = "EyeSupportLeg";
                    leg.transform.SetParent(eyeRoot, true);
                    leg.transform.position = (foot + top) * 0.5f;
                    leg.transform.localScale = new Vector3(2.4f, 2.4f, lv.magnitude);
                    leg.transform.rotation = Quaternion.LookRotation(lv.normalized, Vector3.up);
                    leg.GetComponent<MeshRenderer>().sharedMaterial = legMat;
                    UnityEngine.Object.DestroyImmediate(leg.GetComponent<Collider>());
                }
            }

            var hub = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            hub.name = "EyeHub";
            hub.transform.SetParent(eyeRoot, true);
            hub.transform.position = hubPos;
            hub.transform.localScale = new Vector3(12f, 5.5f, 12f);
            hub.transform.rotation = Quaternion.FromToRotation(Vector3.up, axleDir);
            hub.GetComponent<MeshRenderer>().sharedMaterial = gold;
            UnityEngine.Object.DestroyImmediate(hub.GetComponent<Collider>());
        }

        private static void BuildCenturyClock(OsmLandmarkDto lm, Dictionary<string, Material> mats, Transform parent)
        {
            var root = new GameObject("Landmark_世纪钟").transform;
            root.SetParent(parent, false);
            root.position = new Vector3(lm.x, 0f, lm.z);

            var plinth = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            plinth.name = "ClockPlinth";
            plinth.transform.SetParent(root, false);
            plinth.transform.localPosition = new Vector3(0f, 2.5f, 0f);
            plinth.transform.localScale = new Vector3(14f, 2.5f, 14f);
            plinth.GetComponent<MeshRenderer>().sharedMaterial = mats["Concrete"];

            var pillar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pillar.name = "ClockPillar";
            pillar.transform.SetParent(root, false);
            pillar.transform.localPosition = new Vector3(0f, 15.5f, 0f);
            pillar.transform.localScale = new Vector3(12.2f, 15.5f, 12.2f);
            pillar.GetComponent<MeshRenderer>().sharedMaterial = mats["ClockGold"];

            var dial = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            dial.name = "ClockDial";
            dial.transform.SetParent(root, false);
            dial.transform.localPosition = new Vector3(0f, 30f, 0f);
            dial.transform.localRotation = Quaternion.Euler(90f, -35f, 0f);
            dial.transform.localScale = new Vector3(15.5f, 1.8f, 15.5f);
            dial.GetComponent<MeshRenderer>().sharedMaterial = mats["EyeGold"];
            UnityEngine.Object.DestroyImmediate(dial.GetComponent<Collider>());
        }

        // ── 场景环境与启动入口（玩法对象交由运行时 GameBootstrap 唯一创建）──

        private static void SetupGameplayObjects(RoadGraphAsset graphAsset, Light sunLight, Volume globalVolume,
                                                 Dictionary<string, Material> mats)
        {
            var envGo = new GameObject("Environment");
            var dayNight = envGo.AddComponent<DayNightController>();
            dayNight.SunLight = sunLight;
            dayNight.GlobalVolume = globalVolume;
            dayNight.WaterMaterial = mats["Water"];
            dayNight.EyeGoldMaterial = mats["EyeGold"];
            dayNight.BridgeNeonMaterial = mats["BridgeNeon"];
            dayNight.StreetLampGlowMaterial = mats["StreetLampGlow"];
            dayNight.StorefrontMaterial = mats["Storefront"];
            dayNight.SkylineCrownMaterial = mats["SkylineCrown"];
            dayNight.BuildingMaterials = new[]
            {
                mats["Bld_0"], mats["Bld_1"], mats["Bld_2"],
                mats["Bld_3"], mats["Bld_4"], mats["Bld_5"]
            };
            dayNight.SetTimeOfDay(15.0f);

            var bootGo = new GameObject("__Bootstrap");
            var boot = bootGo.AddComponent<GameBootstrap>();
            boot.GraphAsset = graphAsset;
        }

        private static void UpdateBuildSettingsScenes()
        {
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true)
            };
        }
    }
}

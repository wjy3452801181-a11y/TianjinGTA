using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace TianjinGTA.EditorTools
{
    /// <summary>
    /// 海河九桥地标造型与两岸亲水步道华灯合批构建器。
    /// 全部造型构件均为纯视觉合批静态网格（无物理碰撞，且跨置于外侧护栏之外），
    /// 零阻挡行车与路障，仅占极少 Draw Call，同时在白昼与海河夜景下呈现鲜明的天津城市天际线。
    /// </summary>
    public static class IconicBridgeBuilder
    {
        private class MeshBatcher
        {
            private readonly Dictionary<string, List<Vector3>> _verts = new Dictionary<string, List<Vector3>>();
            private readonly Dictionary<string, List<int>> _tris = new Dictionary<string, List<int>>();

            public void AddBox(string matKey, Vector3 center, Quaternion rot, Vector3 size)
            {
                Ensure(matKey, out var v, out var t);
                Vector3 hx = rot * new Vector3(size.x * 0.5f, 0f, 0f);
                Vector3 hy = rot * new Vector3(0f, size.y * 0.5f, 0f);
                Vector3 hz = rot * new Vector3(0f, 0f, size.z * 0.5f);

                Vector3 p000 = center - hx - hy - hz;
                Vector3 p100 = center + hx - hy - hz;
                Vector3 p101 = center + hx - hy + hz;
                Vector3 p001 = center - hx - hy + hz;
                Vector3 p010 = center - hx + hy - hz;
                Vector3 p110 = center + hx + hy - hz;
                Vector3 p111 = center + hx + hy + hz;
                Vector3 p011 = center - hx + hy + hz;

                Quad(v, t, p000, p100, p110, p010); // -Z
                Quad(v, t, p101, p001, p011, p111); // +Z
                Quad(v, t, p001, p000, p010, p011); // -X
                Quad(v, t, p100, p101, p111, p110); // +X
                Quad(v, t, p010, p110, p111, p011); // +Y
                Quad(v, t, p001, p101, p100, p000); // -Y
            }

            public void AddBeam(string matKey, Vector3 a, Vector3 b, float thicknessX, float thicknessY, Vector3 upHint)
            {
                Vector3 d = b - a;
                float len = d.magnitude;
                if (len < 0.05f) return;
                Vector3 fwd = d / len;
                if (Mathf.Abs(Vector3.Dot(fwd, upHint.normalized)) > 0.96f)
                    upHint = Vector3.right;
                Quaternion rot = Quaternion.LookRotation(fwd, upHint);
                AddBox(matKey, (a + b) * 0.5f, rot, new Vector3(thicknessX, thicknessY, len));
            }

            private void Ensure(string key, out List<Vector3> v, out List<int> t)
            {
                if (!_verts.TryGetValue(key, out v))
                {
                    v = new List<Vector3>(2048);
                    t = new List<int>(4096);
                    _verts[key] = v;
                    _tris[key] = t;
                }
                else t = _tris[key];
            }

            private static void Quad(List<Vector3> v, List<int> t, Vector3 bl, Vector3 br, Vector3 tr, Vector3 tl)
            {
                int i = v.Count;
                v.Add(bl); v.Add(br); v.Add(tr); v.Add(tl);
                t.Add(i); t.Add(i + 3); t.Add(i + 2);
                t.Add(i); t.Add(i + 2); t.Add(i + 1);
            }

            public void FlushToScene(Transform parent, Dictionary<string, Material> mats, Object assetContainer, string prefix)
            {
                foreach (var kv in _verts)
                {
                    string key = kv.Key;
                    var v = kv.Value;
                    if (v.Count == 0 || !mats.TryGetValue(key, out var mat)) continue;

                    var mesh = new Mesh
                    {
                        name = $"{prefix}_{key}",
                        indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16
                    };
                    mesh.SetVertices(v);
                    mesh.SetTriangles(_tris[key], 0);
                    mesh.RecalculateNormals();
                    mesh.RecalculateBounds();
                    if (assetContainer != null)
                        AssetDatabase.AddObjectToAsset(mesh, assetContainer);

                    var go = new GameObject($"{prefix}_{key}");
                    go.transform.SetParent(parent, false);
                    go.isStatic = true;
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = mat;
                    mr.shadowCastingMode = key.Contains("Neon") || key.Contains("Glow")
                        ? ShadowCastingMode.Off
                        : ShadowCastingMode.On;
                }
            }
        }

        public static void EnsureBridgeMaterials(Dictionary<string, Material> mats, string matDir)
        {
            void AddMat(string key, Color col, float smooth, bool emissive = false, Color em = default)
            {
                string path = $"{matDir}/{key}.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null)
                {
                    m = MaterialHelper.CreateLitMaterial(key, col, smooth, emissive, em);
                    AssetDatabase.CreateAsset(m, path);
                }
                else
                {
                    MaterialHelper.ApplyLitProperties(m, col, smooth, emissive, em);
                    EditorUtility.SetDirty(m);
                }
                mats[key] = m;
            }

            AddMat("BridgeSteelRed",   new Color(0.76f, 0.16f, 0.14f), 0.42f); // 金钢桥标志性中国红彩虹钢拱
            AddMat("BridgeWhiteArch",  new Color(0.90f, 0.92f, 0.95f), 0.50f); // 大沽桥日月双拱 / 进步桥飞鱼白拱 / 赤峰桥斜塔
            AddMat("BridgeSteelDark",  new Color(0.22f, 0.25f, 0.29f), 0.48f); // 解放桥百年开启钢桁架 / 金汤桥铁桁架
            AddMat("BridgeStoneGold",  new Color(0.78f, 0.66f, 0.42f), 0.35f); // 北安桥欧式凯旋柱与金色铜雕 / 狮子林桥石狮望柱
            AddMat("BridgeNeon",       new Color(1.00f, 0.80f, 0.38f), 0.60f, true, new Color(0.55f, 0.36f, 0.12f));
            AddMat("StreetLampGlow",   new Color(1.00f, 0.90f, 0.65f), 0.70f, true, new Color(0.35f, 0.25f, 0.10f));
            AddMat("TreeTrunk",        new Color(0.30f, 0.22f, 0.16f), 0.12f);
            AddMat("HaiheFoliage",     new Color(0.20f, 0.44f, 0.22f), 0.18f);
            AddMat("HaiheFoliageAlt",  new Color(0.28f, 0.50f, 0.24f), 0.20f);
        }

        public static void BuildAll(OsmManifestDto mf, List<Vector4> embankmentSegments,
                                    Dictionary<string, Material> mats, Transform landmarksRoot, Object assetContainer)
        {
            var bridgesGroup = new GameObject("HaiheBridges").transform;
            bridgesGroup.SetParent(landmarksRoot, false);

            var batch = new MeshBatcher();

            if (mf.bridges != null)
            {
                // 按 baseName 归并（金钢桥优先取上层 +11.5m 作为彩虹大拱基座）
                var byBase = new Dictionary<string, OsmBridgeDto>();
                for (int i = 0; i < mf.bridges.Length; i++)
                {
                    var b = mf.bridges[i];
                    string bn = string.IsNullOrEmpty(b.baseName) ? b.name : b.baseName;
                    if (!byBase.TryGetValue(bn, out var prev) || b.layer > prev.layer)
                        byBase[bn] = b;
                }

                foreach (var kv in byBase)
                {
                    string bn = kv.Key;
                    var b = kv.Value;
                    Vector3 center = new Vector3(b.centerX, b.centerY, b.centerZ);
                    Vector3 across = new Vector3(b.acrossX, 0f, b.acrossZ);
                    if (across.sqrMagnitude < 1e-4f) across = new Vector3(0.7f, 0f, 0.7f);
                    across.Normalize();
                    Vector3 side = new Vector3(-across.z, 0f, across.x);

                    var anchor = new GameObject($"BridgeLandmark_{bn}");
                    anchor.transform.SetParent(bridgesGroup, false);
                    anchor.transform.position = center;

                    // 双幅并行桥面宽约 18~26m，外扩至桥宽外侧，确保绝不挡住任何行车道与设卡点
                    float halfOut = Mathf.Max(b.width * 0.5f + 8.5f, 14.5f);
                    float span = Mathf.Clamp(b.span > 20f ? b.span * 0.75f : 86f, 64f, 118f);

                    switch (bn)
                    {
                        case "金钢桥":
                            BuildRainbowTwinArch(batch, center, across, side, halfOut, span, 24f, "BridgeSteelRed", true);
                            break;
                        case "大沽桥":
                            BuildDaguSunMoonArches(batch, center, across, side, halfOut, span);
                            break;
                        case "解放桥":
                            BuildSteelTrussBridge(batch, center, across, side, Mathf.Max(b.width * 0.5f + 2.2f, 10.8f), span, 11.2f, 3);
                            break;
                        case "金汤桥":
                            BuildSteelTrussBridge(batch, center, across, side, Mathf.Max(b.width * 0.5f + 2.2f, 9.8f), span * 0.85f, 9.2f, 3);
                            break;
                        case "进步桥":
                            BuildRainbowTwinArch(batch, center, across, side, halfOut, span, 18.5f, "BridgeWhiteArch", false);
                            break;
                        case "北安桥":
                            BuildBeianClassicalTowers(batch, center, across, side, halfOut, span * 0.72f);
                            break;
                        case "赤峰桥":
                            BuildChifengInclinedMast(batch, center, across, side, halfOut + 2f, span);
                            break;
                        case "狮子林桥":
                            BuildShizilinLionPillars(batch, center, across, side, Mathf.Max(b.width * 0.5f + 2.4f, 11.5f), span * 0.82f);
                            break;
                        default:
                            // 永乐桥（上方已有天津之眼）加设桥舷夜景霓虹灯带
                            BuildDeckNeonTrim(batch, center, across, side, halfOut, span * 0.75f);
                            break;
                    }
                }
            }

            // 沿 3.75km 海河两岸亲水步道批量布置欧式华灯灯杆与暖金灯球
            BuildRiversidePromenadeLamps(batch, embankmentSegments);

            batch.FlushToScene(bridgesGroup, mats, assetContainer, "HaiheIconicBatch");
        }

        private static void BuildRainbowTwinArch(MeshBatcher batch, Vector3 center, Vector3 across, Vector3 side,
                                                 float halfOut, float span, float archHeight, string archMat, bool withTopBracing)
        {
            const int segs = 14;
            float halfSpan = span * 0.5f;

            for (int lr = -1; lr <= 1; lr += 2)
            {
                Vector3 lat = side * (lr * halfOut);
                Vector3 prev = Vector3.zero;
                for (int i = 0; i <= segs; i++)
                {
                    float u = i / (float)segs;
                    float x = Mathf.Lerp(-halfSpan, halfSpan, u);
                    float y = Mathf.Sin(u * Mathf.PI) * archHeight;
                    Vector3 pt = center + across * x + lat + Vector3.up * y;
                    if (i > 0)
                    {
                        batch.AddBeam(archMat, prev, pt, 1.55f, 1.65f, Vector3.up);
                        batch.AddBeam("BridgeNeon", prev + Vector3.up * 0.95f, pt + Vector3.up * 0.95f, 0.38f, 0.32f, Vector3.up);
                    }
                    if (i > 1 && i < segs - 1 && y > 3.5f)
                    {
                        Vector3 deckFoot = center + across * x + lat;
                        batch.AddBeam("BridgeWhiteArch", deckFoot, pt, 0.24f, 0.24f, across);
                    }
                    prev = pt;
                }
            }

            if (withTopBracing)
            {
                for (int i = 3; i <= segs - 3; i += 2)
                {
                    float u = i / (float)segs;
                    float x = Mathf.Lerp(-halfSpan, halfSpan, u);
                    float y = Mathf.Sin(u * Mathf.PI) * archHeight;
                    if (y < 9.5f) continue; // 保证桥面上方净空 > 9.5m
                    Vector3 pL = center + across * x - side * halfOut + Vector3.up * y;
                    Vector3 pR = center + across * x + side * halfOut + Vector3.up * y;
                    batch.AddBeam(archMat, pL, pR, 0.85f, 0.85f, Vector3.up);
                }
            }
            BuildDeckNeonTrim(batch, center, across, side, halfOut, span);
        }

        private static void BuildDaguSunMoonArches(MeshBatcher batch, Vector3 center, Vector3 across, Vector3 side,
                                                   float halfOut, float span)
        {
            // 大沽桥标志性不对称“日月双拱”：一侧 36m 外倾大日拱，另一侧 23m 外倾月拱 + 扇形拉索
            const int segs = 16;
            float halfSpan = span * 0.5f;
            float[] heights = { 36f, 23f };
            float[] tilts = { 7.5f, 5.5f };

            for (int idx = 0; idx < 2; idx++)
            {
                int lr = idx == 0 ? -1 : 1;
                float h = heights[idx];
                float tiltOut = tilts[idx];
                Vector3 prev = Vector3.zero;

                for (int i = 0; i <= segs; i++)
                {
                    float u = i / (float)segs;
                    float x = Mathf.Lerp(-halfSpan, halfSpan, u);
                    float s = Mathf.Sin(u * Mathf.PI);
                    Vector3 pt = center + across * x + side * (lr * (halfOut + s * tiltOut)) + Vector3.up * (s * h);
                    if (i > 0)
                    {
                        batch.AddBeam("BridgeWhiteArch", prev, pt, 1.7f, 1.7f, Vector3.up);
                        batch.AddBeam("BridgeNeon", prev + Vector3.up * 0.95f, pt + Vector3.up * 0.95f, 0.42f, 0.35f, Vector3.up);
                    }
                    if (i >= 2 && i <= segs - 2 && i % 2 == 0)
                    {
                        Vector3 deckEdge = center + across * (x * 0.88f) + side * (lr * (halfOut - 1.2f));
                        batch.AddBeam("BridgeWhiteArch", deckEdge, pt, 0.22f, 0.22f, across);
                    }
                    prev = pt;
                }
            }
            BuildDeckNeonTrim(batch, center, across, side, halfOut, span);
        }

        private static void BuildSteelTrussBridge(MeshBatcher batch, Vector3 center, Vector3 across, Vector3 side,
                                                  float halfOut, float span, float trussH, int bays)
        {
            // 解放桥 / 金汤桥：百年钢桁架风貌（带曲弦拱顶与高净空横联门架）
            float bayLen = span / bays;
            float startX = -span * 0.5f;
            const int panelsPerBay = 4;

            for (int b = 0; b < bays; b++)
            {
                float bx0 = startX + b * bayLen;
                for (int lr = -1; lr <= 1; lr += 2)
                {
                    Vector3 lat = side * (lr * halfOut);
                    Vector3 prevTop = Vector3.zero;
                    for (int p = 0; p <= panelsPerBay; p++)
                    {
                        float u = p / (float)panelsPerBay;
                        float x = bx0 + u * bayLen;
                        float h = trussH * (0.62f + 0.38f * Mathf.Sin(u * Mathf.PI));
                        Vector3 btm = center + across * x + lat;
                        Vector3 top = btm + Vector3.up * h;

                        batch.AddBeam("BridgeSteelDark", btm, top, 0.65f, 0.65f, across);
                        if (p > 0)
                        {
                            batch.AddBeam("BridgeSteelDark", prevTop, top, 0.78f, 0.78f, Vector3.up);
                            Vector3 prevBtm = center + across * (bx0 + (p - 1f) / panelsPerBay * bayLen) + lat;
                            batch.AddBeam("BridgeSteelDark", prevBtm, top, 0.42f, 0.42f, side);
                        }
                        prevTop = top;
                    }
                }

                // 每跨中点高净空顶部门架横梁
                float midX = bx0 + bayLen * 0.5f;
                Vector3 topL = center + across * midX - side * halfOut + Vector3.up * trussH;
                Vector3 topR = center + across * midX + side * halfOut + Vector3.up * trussH;
                batch.AddBeam("BridgeSteelDark", topL, topR, 0.75f, 0.75f, Vector3.up);
                batch.AddBeam("BridgeNeon", topL + Vector3.down * 0.5f, topR + Vector3.down * 0.5f, 0.30f, 0.25f, Vector3.up);
            }
            BuildDeckNeonTrim(batch, center, across, side, halfOut, span);
        }

        private static void BuildBeianClassicalTowers(MeshBatcher batch, Vector3 center, Vector3 across, Vector3 side,
                                                      float halfOut, float towerSpan)
        {
            // 北安桥：四座巴黎亚历山大三世桥风格欧式桥头堡凯旋柱 + 金色雕塑顶冠
            Quaternion rot = Quaternion.LookRotation(across, Vector3.up);
            float halfX = towerSpan * 0.5f;
            for (int fb = -1; fb <= 1; fb += 2)
            {
                for (int lr = -1; lr <= 1; lr += 2)
                {
                    Vector3 basePos = center + across * (fb * halfX) + side * (lr * halfOut);
                    batch.AddBox("Concrete", basePos + Vector3.up * 2.5f, rot, new Vector3(4.2f, 5.0f, 4.2f));
                    batch.AddBox("BridgeStoneGold", basePos + Vector3.up * 10.5f, rot, new Vector3(2.8f, 11.0f, 2.8f));
                    batch.AddBox("EyeGold", basePos + Vector3.up * 18.2f, rot, new Vector3(2.0f, 4.2f, 2.0f));
                    batch.AddBox("BridgeNeon", basePos + Vector3.up * 5.2f, rot, new Vector3(4.5f, 0.45f, 4.5f));
                }
            }
            BuildDeckNeonTrim(batch, center, across, side, halfOut, towerSpan * 1.25f);
        }

        private static void BuildChifengInclinedMast(MeshBatcher batch, Vector3 center, Vector3 across, Vector3 side,
                                                     float halfOut, float span)
        {
            // 赤峰桥：64m 巨型外倾白色风帆独塔斜拉桥 + 双侧扇形斜拉索
            Vector3 towerFootL = center - across * 10f - side * halfOut;
            Vector3 towerFootR = center - across * 10f + side * halfOut;
            Vector3 mastApex = center + across * 16f + Vector3.up * 62f;

            batch.AddBeam("BridgeWhiteArch", towerFootL, mastApex, 2.6f, 2.8f, Vector3.up);
            batch.AddBeam("BridgeWhiteArch", towerFootR, mastApex, 2.6f, 2.8f, Vector3.up);
            batch.AddBeam("BridgeNeon", mastApex + Vector3.down * 6f, mastApex + Vector3.up * 3f, 3.0f, 3.0f, Vector3.up);

            // 两侧桥面扇形斜拉索
            for (int lr = -1; lr <= 1; lr += 2)
            {
                for (int c = -3; c <= 4; c++)
                {
                    if (c == 0) continue;
                    float x = c * (span * 0.11f);
                    Vector3 anchor = center + across * x + side * (lr * (halfOut - 1.0f));
                    Vector3 mastAttach = Vector3.Lerp(mastApex + Vector3.down * 16f, mastApex, Mathf.Abs(c) / 4f);
                    batch.AddBeam("BridgeWhiteArch", anchor, mastAttach, 0.22f, 0.22f, across);
                }
            }
            BuildDeckNeonTrim(batch, center, across, side, halfOut, span);
        }

        private static void BuildShizilinLionPillars(MeshBatcher batch, Vector3 center, Vector3 across, Vector3 side,
                                                     float halfOut, float span)
        {
            // 狮子林桥：两侧汉白玉/暖石望柱阵列与金色石狮雕像顶饰
            Quaternion rot = Quaternion.LookRotation(across, Vector3.up);
            const int pairs = 6;
            for (int i = 0; i < pairs; i++)
            {
                float x = Mathf.Lerp(-span * 0.5f, span * 0.5f, i / (float)(pairs - 1));
                for (int lr = -1; lr <= 1; lr += 2)
                {
                    Vector3 p = center + across * x + side * (lr * halfOut);
                    batch.AddBox("Concrete", p + Vector3.up * 1.6f, rot, new Vector3(1.2f, 3.2f, 1.2f));
                    batch.AddBox("BridgeStoneGold", p + Vector3.up * 3.7f, rot, new Vector3(0.95f, 1.1f, 1.3f));
                }
            }
            BuildDeckNeonTrim(batch, center, across, side, halfOut, span);
        }

        private static void BuildDeckNeonTrim(MeshBatcher batch, Vector3 center, Vector3 across, Vector3 side,
                                              float halfOut, float span)
        {
            float hs = span * 0.5f;
            for (int lr = -1; lr <= 1; lr += 2)
            {
                Vector3 a = center - across * hs + side * (lr * halfOut) + Vector3.down * 0.35f;
                Vector3 b = center + across * hs + side * (lr * halfOut) + Vector3.down * 0.35f;
                batch.AddBeam("BridgeNeon", a, b, 0.42f, 0.36f, Vector3.up);
            }
        }

        private static void BuildRiversidePromenadeLamps(MeshBatcher batch, List<Vector4> embankmentSegments)
        {
            if (embankmentSegments == null || embankmentSegments.Count == 0) return;

            float lampAccum = 14f;
            float treeAccum = 8f;
            const float lampSpacing = 44f;
            const float treeSpacing = 29f;
            int treeSerial = 0;

            for (int i = 0; i < embankmentSegments.Count; i++)
            {
                Vector4 seg = embankmentSegments[i];
                Vector2 a = new Vector2(seg.x, seg.y);
                Vector2 b = new Vector2(seg.z, seg.w);
                Vector2 ab = b - a;
                float len = ab.magnitude;
                if (len < 0.5f) continue;

                Vector2 dir = ab / len;
                Vector3 along = new Vector3(dir.x, 0f, dir.y);
                Vector3 inward = new Vector3(dir.y, 0f, -dir.x);
                Vector3 midBase = new Vector3((a.x + b.x) * 0.5f, 0f, (a.y + b.y) * 0.5f);
                Quaternion segRot = Quaternion.LookRotation(along, Vector3.up);

                // 1) 海河欧式经典双球华灯（铸铁基座 + 锥形灯柱 + 弧形挑臂 + 双暖金灯球）
                lampAccum += len;
                if (lampAccum >= lampSpacing)
                {
                    lampAccum = 0f;
                    Vector3 p = midBase + inward * 1.15f;
                    batch.AddBox("BridgeSteelDark", p + Vector3.up * 0.45f, segRot, new Vector3(0.55f, 0.90f, 0.55f));
                    batch.AddBox("BridgeSteelDark", p + Vector3.up * 3.55f, segRot, new Vector3(0.20f, 5.40f, 0.20f));
                    batch.AddBox("BridgeSteelDark", p + Vector3.up * 6.05f, segRot, new Vector3(0.18f, 0.18f, 1.95f));
                    batch.AddBox("BridgeStoneGold", p + Vector3.up * 6.38f, segRot, new Vector3(0.26f, 0.35f, 0.26f));
                    batch.AddBox("StreetLampGlow", p + Vector3.up * 6.35f + along * 0.85f, segRot, new Vector3(0.56f, 0.62f, 0.56f));
                    batch.AddBox("StreetLampGlow", p + Vector3.up * 6.35f - along * 0.85f, segRot, new Vector3(0.56f, 0.62f, 0.56f));
                }

                // 2) 海河亲水步道行道树与垂柳（纯视觉合批低模多层树冠，无碰撞体，位于 6.8m 亲水步道靠陆侧）
                treeAccum += len;
                if (treeAccum >= treeSpacing)
                {
                    treeAccum = 0f;
                    treeSerial++;
                    Vector3 tp = midBase + inward * 3.85f;
                    float scale = 0.85f + (treeSerial % 4) * 0.14f;
                    Quaternion treeRot = Quaternion.Euler(0f, (treeSerial * 53f) % 360f, 0f);
                    string leafMat = (treeSerial % 2 == 0) ? "HaiheFoliage" : "HaiheFoliageAlt";

                    // 树池围石 + 树干
                    batch.AddBox("Concrete", tp + Vector3.up * 0.16f, treeRot, new Vector3(1.5f, 0.32f, 1.5f));
                    batch.AddBox("TreeTrunk", tp + Vector3.up * (1.55f * scale), treeRot, new Vector3(0.36f * scale, 3.1f * scale, 0.36f * scale));
                    // 错层立体低模树冠（下层宽冠 + 中层交错冠 + 顶冠）
                    batch.AddBox(leafMat, tp + Vector3.up * (3.65f * scale), treeRot, new Vector3(3.1f * scale, 1.85f * scale, 3.1f * scale));
                    batch.AddBox(leafMat, tp + Vector3.up * (4.95f * scale), treeRot * Quaternion.Euler(0f, 45f, 0f), new Vector3(2.35f * scale, 1.65f * scale, 2.35f * scale));
                    batch.AddBox(leafMat, tp + Vector3.up * (5.95f * scale), treeRot, new Vector3(1.35f * scale, 1.05f * scale, 1.35f * scale));
                }
            }
        }
    }
}

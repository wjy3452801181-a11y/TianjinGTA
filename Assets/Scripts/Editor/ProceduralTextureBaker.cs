using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace TianjinGTA.EditorTools
{
    /// <summary>
    /// 高精细程序化 PBR 城市建筑与道路贴图烘焙器：
    /// - 双向/单向 512px 道路标线与柏油法线贴图
    /// - 6 套天津风貌区独立 512px 建筑 PBR 贴图组（漫反射 + 凹凸法线 _BumpMap + 玻璃/砖石金属光滑度 _MetallicGlossMap + 万家灯火 _EmissionMap）
    ///   · Bld_0 古文化街/老城厢：津派青砖灰瓦 + 木格栅窗棂 + 雕石窗台
    ///   · Bld_1 意式风情区：红砖洋楼 + 半圆拱窗 + 欧式百叶窗 + 米白石材腰线
    ///   · Bld_2 天津站枢纽：拉丝金属幕板 + 宽景带状玻璃 + 钢结构竖肋
    ///   · Bld_3 津塔/和平CBD：高反光玻璃幕墙 + 铝合金竖挺 + 室内吊顶百叶 + 办公楼夜景
    ///   · Bld_4 津湾广场/解放北路：百年欧式砂岩雕石 + 古典拱顶高窗 + 壁柱腰线
    ///   · Bld_5 城市商住高层：退台玻璃阳台 + 空调外机百叶格 + 暖白居家窗灯
    /// - 临街底商橱窗与招牌 PBR 贴图组 (Storefront)
    /// - 平屋顶防水卷材 (Bld_Roof) 与意式红瓦/津派灰瓦斜坡屋顶 PBR 贴图组 (RoofTileRed / RoofTileGrey)
    /// </summary>
    public static class ProceduralTextureBaker
    {
        private const string TexDir = "Assets/Materials/OSM/Textures";

        public static void BakeAndAssignTextures(Dictionary<string, Material> mats)
        {
            Directory.CreateDirectory(TexDir);

            // 1) 512px 道路贴图 + 柏油微颗粒法线
            string roadTwoPath = $"{TexDir}/RoadTwoWay.png";
            string roadOnePath = $"{TexDir}/RoadOneWay.png";
            string roadNormPath = $"{TexDir}/RoadNormal.png";
            WritePng(roadTwoPath, GenerateRoadTexture(twoWay: true, out var roadH));
            WritePng(roadOnePath, GenerateRoadTexture(twoWay: false, out _));
            WritePng(roadNormPath, HeightToNormalTexture(roadH, 512, 512, 1.35f));

            // 2) 6 大天津建筑风貌 PBR 贴图组
            var stylePaths = new (string baseP, string normP, string metP, string emP)[6];
            for (int s = 0; s < 6; s++)
            {
                GenerateStyleFacadePBR(s, out var baseTex, out var normTex, out var metTex, out var emTex);
                string bp = $"{TexDir}/Facade_{s}_Base.png";
                string np = $"{TexDir}/Facade_{s}_Normal.png";
                string mp = $"{TexDir}/Facade_{s}_MetGloss.png";
                string ep = $"{TexDir}/Facade_{s}_Emissive.png";
                WritePng(bp, baseTex);
                WritePng(np, normTex);
                WritePng(mp, metTex);
                WritePng(ep, emTex);
                stylePaths[s] = (bp, np, mp, ep);
            }

            // 3) 临街首层商业底商 PBR 贴图组
            GenerateStorefrontPBR(out var sfBase, out var sfNorm, out var sfMet, out var sfEm);
            string sfBaseP = $"{TexDir}/Storefront_Base.png";
            string sfNormP = $"{TexDir}/Storefront_Normal.png";
            string sfMetP = $"{TexDir}/Storefront_MetGloss.png";
            string sfEmP = $"{TexDir}/Storefront_Emissive.png";
            WritePng(sfBaseP, sfBase);
            WritePng(sfNormP, sfNorm);
            WritePng(sfMetP, sfMet);
            WritePng(sfEmP, sfEm);

            // 4) 平屋顶与红瓦/灰瓦坡屋顶 PBR 贴图
            GenerateFlatRoofPBR(out var rfBase, out var rfNorm);
            string rfBaseP = $"{TexDir}/RoofFlat_Base.png";
            string rfNormP = $"{TexDir}/RoofFlat_Normal.png";
            WritePng(rfBaseP, rfBase);
            WritePng(rfNormP, rfNorm);

            GenerateTiledRoofPBR(out var rtRed, out var rtGrey, out var rtNorm);
            string rtRedP = $"{TexDir}/RoofTileRed_Base.png";
            string rtGreyP = $"{TexDir}/RoofTileGrey_Base.png";
            string rtNormP = $"{TexDir}/RoofTile_Normal.png";
            WritePng(rtRedP, rtRed);
            WritePng(rtGreyP, rtGrey);
            WritePng(rtNormP, rtNorm);

            AssetDatabase.Refresh();

            // 统一配置导入参数并绑定到材质
            var roadTwoTex = ConfigureAndLoad(roadTwoPath, isNormal: false, sRgb: true, aniso: 8);
            var roadOneTex = ConfigureAndLoad(roadOnePath, isNormal: false, sRgb: true, aniso: 8);
            var roadNormTex = ConfigureAndLoad(roadNormPath, isNormal: true, sRgb: false, aniso: 4);

            if (mats.TryGetValue("Asphalt", out var asphalt))
                BindSurface(asphalt, roadTwoTex, roadNormTex, null, null, new Color(0.96f, 0.96f, 0.98f), 0.24f, 0.45f);
            if (mats.TryGetValue("AsphaltOneWay", out var asphaltOne))
                BindSurface(asphaltOne, roadOneTex, roadNormTex, null, null, new Color(0.96f, 0.96f, 0.98f), 0.24f, 0.45f);
            if (mats.TryGetValue("BridgeDeck", out var bridgeDeck))
                BindSurface(bridgeDeck, roadOneTex, roadNormTex, null, null, new Color(1.00f, 0.99f, 0.98f), 0.28f, 0.40f);

            for (int s = 0; s < 6; s++)
            {
                if (!mats.TryGetValue($"Bld_{s}", out var bm) || bm == null) continue;
                var bt = ConfigureAndLoad(stylePaths[s].baseP, isNormal: false, sRgb: true, aniso: 8);
                var nt = ConfigureAndLoad(stylePaths[s].normP, isNormal: true, sRgb: false, aniso: 6);
                var mt = ConfigureAndLoad(stylePaths[s].metP, isNormal: false, sRgb: false, aniso: 4);
                var et = ConfigureAndLoad(stylePaths[s].emP, isNormal: false, sRgb: true, aniso: 4);
                // 纹理本身已包含该天津风貌区的精细真实砖石/幕墙色板，基底色设近白避免二次压暗
                BindSurface(bm, bt, nt, mt, et, Color.white, 1.0f, s == 3 ? 0.65f : 0.95f);
                if (bm.HasProperty("_EmissionColor")) bm.SetColor("_EmissionColor", Color.black);
                EditorUtility.SetDirty(bm);
            }

            if (mats.TryGetValue("Storefront", out var sfMat))
            {
                var bt = ConfigureAndLoad(sfBaseP, false, true, 8);
                var nt = ConfigureAndLoad(sfNormP, true, false, 6);
                var mt = ConfigureAndLoad(sfMetP, false, false, 4);
                var et = ConfigureAndLoad(sfEmP, false, true, 4);
                BindSurface(sfMat, bt, nt, mt, et, Color.white, 1.0f, 0.85f);
                if (sfMat.HasProperty("_EmissionColor")) sfMat.SetColor("_EmissionColor", new Color(0.18f, 0.16f, 0.14f));
                EditorUtility.SetDirty(sfMat);
            }

            if (mats.TryGetValue("Bld_Roof", out var rfMat))
            {
                var bt = ConfigureAndLoad(rfBaseP, false, true, 6);
                var nt = ConfigureAndLoad(rfNormP, true, false, 4);
                BindSurface(rfMat, bt, nt, null, null, Color.white, 0.16f, 0.65f);
                EditorUtility.SetDirty(rfMat);
            }

            var tileNormTex = ConfigureAndLoad(rtNormP, true, false, 6);
            if (mats.TryGetValue("RoofTileRed", out var rRedMat))
            {
                var bt = ConfigureAndLoad(rtRedP, false, true, 8);
                BindSurface(rRedMat, bt, tileNormTex, null, null, Color.white, 0.28f, 1.05f);
                EditorUtility.SetDirty(rRedMat);
            }
            if (mats.TryGetValue("RoofTileGrey", out var rGreyMat))
            {
                var bt = ConfigureAndLoad(rtGreyP, false, true, 8);
                BindSurface(rGreyMat, bt, tileNormTex, null, null, Color.white, 0.24f, 1.05f);
                EditorUtility.SetDirty(rGreyMat);
            }
        }

        private static void BindSurface(Material mat, Texture2D baseMap, Texture2D normMap,
                                        Texture2D metGlossMap, Texture2D emMap,
                                        Color tint, float smoothness, float bumpScale)
        {
            if (mat == null) return;
            mat.color = tint;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", tint);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", baseMap);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", baseMap);

            if (normMap != null && mat.HasProperty("_BumpMap"))
            {
                mat.EnableKeyword("_NORMALMAP");
                mat.SetTexture("_BumpMap", normMap);
                if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", bumpScale);
            }

            if (metGlossMap != null && mat.HasProperty("_MetallicGlossMap"))
            {
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                mat.SetTexture("_MetallicGlossMap", metGlossMap);
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
                if (mat.HasProperty("_GlossMapScale")) mat.SetFloat("_GlossMapScale", smoothness);
            }
            else
            {
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
                if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);
            }

            if (emMap != null && mat.HasProperty("_EmissionMap"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetTexture("_EmissionMap", emMap);
            }
            EditorUtility.SetDirty(mat);
        }

        private static void WritePng(string path, Texture2D tex)
        {
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        private static Texture2D ConfigureAndLoad(string path, bool isNormal, bool sRgb, int aniso)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null)
            {
                bool dirty = false;
                var targetType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                if (importer.textureType != targetType) { importer.textureType = targetType; dirty = true; }
                if (importer.wrapMode != TextureWrapMode.Repeat) { importer.wrapMode = TextureWrapMode.Repeat; dirty = true; }
                if (importer.filterMode != FilterMode.Trilinear) { importer.filterMode = FilterMode.Trilinear; dirty = true; }
                if (importer.anisoLevel != aniso) { importer.anisoLevel = aniso; dirty = true; }
                if (!isNormal && importer.sRGBTexture != sRgb) { importer.sRGBTexture = sRgb; dirty = true; }
                if (!importer.mipmapEnabled) { importer.mipmapEnabled = true; dirty = true; }
                if (importer.maxTextureSize < 1024) { importer.maxTextureSize = 1024; dirty = true; }
                if (dirty) importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // ── 1) 512px 道路标线与柏油微颗粒 ────────────────────────

        private static Texture2D GenerateRoadTexture(bool twoWay, out float[] heightMap)
        {
            const int S = 512;
            var tex = new Texture2D(S, S, TextureFormat.RGB24, true);
            var px = new Color[S * S];
            heightMap = new float[S * S];

            Color yellow = new Color(0.92f, 0.72f, 0.14f);
            Color white = new Color(0.89f, 0.90f, 0.92f);
            Color curb = new Color(0.35f, 0.36f, 0.38f);

            uint seed = twoWay ? 0xA341316Cu : 0xC8013EA4u;
            for (int y = 0; y < S; y++)
            {
                float v = y / (float)S;
                bool dashOn = (v % 0.25f) < 0.132f;

                for (int x = 0; x < S; x++)
                {
                    float u = x / (float)(S - 1);
                    seed = seed * 1664525u + 1013904223u;
                    float g1 = (((seed >> 16) & 255) / 255f - 0.5f) * 0.036f;
                    float wear = 0.016f * Mathf.Sin(u * Mathf.PI * 4f);
                    float baseV = 0.175f + g1 + wear;
                    Color c = new Color(baseV, baseV + 0.005f, baseV + 0.015f);
                    float h = 0.45f + g1 * 4.5f;

                    if (u < 0.036f || u > 0.964f)
                    {
                        // 路缘石分缝
                        bool joint = (y % 64) < 3;
                        c = joint ? curb * 0.72f : curb;
                        h = joint ? 0.55f : 0.85f;
                    }
                    else if (twoWay)
                    {
                        if (Mathf.Abs(u - 0.060f) < 0.010f || Mathf.Abs(u - 0.940f) < 0.010f)
                            c = white;
                        else if (Mathf.Abs(u - 0.486f) < 0.0085f || Mathf.Abs(u - 0.514f) < 0.0085f)
                            c = yellow;
                        else if (dashOn && (Mathf.Abs(u - 0.275f) < 0.008f || Mathf.Abs(u - 0.725f) < 0.008f))
                            c = white;
                    }
                    else
                    {
                        if (Mathf.Abs(u - 0.064f) < 0.011f) c = yellow;
                        else if (Mathf.Abs(u - 0.936f) < 0.011f) c = white;
                        else if (dashOn && Mathf.Abs(u - 0.50f) < 0.009f) c = white;
                    }

                    px[y * S + x] = c;
                    heightMap[y * S + x] = h;
                }
            }

            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        // ── 2) 6 大天津特色建筑风貌 512px PBR 贴图组 ───────────────

        private static void GenerateStyleFacadePBR(int style,
            out Texture2D baseTex, out Texture2D normTex, out Texture2D metTex, out Texture2D emTex)
        {
            const int S = 512;
            const int cols = 8; // 8 扇窗宽（每 14m 重复一次）
            const int rows = 4; // 4 层楼高（每 12m 重复一次，3m/层）

            baseTex = new Texture2D(S, S, TextureFormat.RGB24, true);
            metTex = new Texture2D(S, S, TextureFormat.RGBA32, true);
            emTex = new Texture2D(S, S, TextureFormat.RGB24, true);

            var basePx = new Color[S * S];
            var metPx = new Color[S * S];
            var emPx = new Color[S * S];
            var height = new float[S * S];

            int cellW = S / cols;
            int cellH = S / rows;

            for (int y = 0; y < S; y++)
            {
                int row = y / cellH;
                float ry = (y % cellH) / (float)cellH;

                for (int x = 0; x < S; x++)
                {
                    int col = x / cellW;
                    float rx = (x % cellW) / (float)cellW;

                    uint cellHash = Hash2(row + style * 37, col + style * 19);
                    float cellRand = (cellHash & 1023u) / 1023f;
                    uint pxHash = Hash2(x + style * 101, y + style * 53);
                    float grain = ((pxHash & 255u) / 255f - 0.5f) * 0.045f;

                    Color albedo;
                    float hVal;
                    float metallic;
                    float smooth;
                    Color em = Color.black;

                    EvaluateArchitecturalPixel(style, row, col, rx, ry, x, y, cellHash, cellRand, grain,
                        out albedo, out hVal, out metallic, out smooth, out em);

                    int idx = y * S + x;
                    basePx[idx] = albedo;
                    height[idx] = hVal;
                    metPx[idx] = new Color(metallic, metallic, metallic, smooth);
                    emPx[idx] = em;
                }
            }

            baseTex.SetPixels(basePx);
            baseTex.Apply(true);
            metTex.SetPixels(metPx);
            metTex.Apply(true);
            emTex.SetPixels(emPx);
            emTex.Apply(true);
            normTex = HeightToNormalTexture(height, S, S, style == 3 ? 2.0f : 3.2f);
        }

        private static void EvaluateArchitecturalPixel(
            int style, int row, int col, float rx, float ry, int px, int py,
            uint cellHash, float cellRand, float grain,
            out Color albedo, out float h, out float metallic, out float smooth, out Color em)
        {
            em = Color.black;
            metallic = 0.02f;
            smooth = 0.16f;
            h = 0.65f;

            // 砖缝/石块纹理因子
            float brickCourse = ((py % 8) < 1) ? 1f : 0f;
            int brickRow = py / 8;
            float brickVert = (((px + (brickRow % 2) * 10) % 20) < 1) ? 1f : 0f;
            float mortar = Mathf.Max(brickCourse, brickVert);

            switch (style)
            {
                case 0: // 老城厢 / 古文化街：津派青砖灰瓦 + 深木雕窗棂 + 暖黄灯笼夜光
                {
                    Color wall = new Color(0.50f, 0.48f, 0.45f) + new Color(grain, grain, grain);
                    if (mortar > 0.5f) { wall *= 0.80f; h = 0.48f; }
                    else h = 0.66f;

                    bool cornice = ry < 0.10f || ry > 0.93f;
                    bool sill = rx > 0.14f && rx < 0.86f && ry >= 0.17f && ry <= 0.24f;
                    bool frame = rx > 0.18f && rx < 0.82f && ry > 0.24f && ry < 0.84f;
                    bool glass = rx > 0.24f && rx < 0.76f && ry > 0.29f && ry < 0.79f;
                    bool lattice = Mathf.Abs(rx - 0.50f) < 0.028f || Mathf.Abs(ry - 0.54f) < 0.032f
                                || Mathf.Abs(rx - 0.37f) < 0.018f || Mathf.Abs(rx - 0.63f) < 0.018f;

                    if (cornice) { albedo = new Color(0.40f, 0.38f, 0.36f); h = 0.84f; }
                    else if (sill) { albedo = new Color(0.62f, 0.59f, 0.54f); h = 0.88f; }
                    else if (glass && !lattice)
                    {
                        float gShade = Mathf.Lerp(0.16f, 0.28f, ry);
                        albedo = new Color(gShade * 0.95f, gShade * 0.90f, gShade * 0.85f);
                        h = 0.18f; smooth = 0.86f; metallic = 0.15f;
                        if (cellRand > 0.38f) em = new Color(1.0f, 0.76f, 0.36f) * Mathf.Lerp(0.55f, 1.0f, ((cellHash >> 10) & 255u) / 255f);
                    }
                    else if (frame) { albedo = new Color(0.30f, 0.15f, 0.11f); h = 0.44f; smooth = 0.30f; } // 朱红深木窗框
                    else { albedo = wall; }
                    break;
                }

                case 1: // 意式风情区：意式红砖洋楼 + 半圆拱窗 + 墨绿欧式百叶 + 米白石材腰线与壁柱
                {
                    Color redBrick = new Color(0.68f, 0.34f, 0.25f) + new Color(grain, grain * 0.7f, grain * 0.5f);
                    if (mortar > 0.5f) { redBrick = new Color(0.76f, 0.70f, 0.62f); h = 0.50f; }
                    else h = 0.68f;

                    bool belt = ry < 0.11f || ry > 0.92f;
                    bool pilaster = rx < 0.07f || rx > 0.93f;
                    // 半圆拱窗几何判定
                    float dx = (rx - 0.50f) / 0.24f;
                    float dyArch = (ry - 0.64f) / 0.19f;
                    bool inArchGlass = (Mathf.Abs(rx - 0.50f) < 0.24f && ry > 0.24f && ry <= 0.64f)
                                    || (ry > 0.64f && (dx * dx + dyArch * dyArch) < 1.0f);
                    bool inArchTrim = (Mathf.Abs(rx - 0.50f) < 0.29f && ry > 0.20f && ry <= 0.64f)
                                   || (ry > 0.64f && (dx * dx * 0.70f + dyArch * dyArch * 0.70f) < 1.0f);
                    bool shutter = !inArchTrim && (rx > 0.10f && rx < 0.21f || rx > 0.79f && rx < 0.90f) && ry > 0.24f && ry < 0.72f;
                    bool mullion = Mathf.Abs(rx - 0.50f) < 0.022f || Mathf.Abs(ry - 0.52f) < 0.024f;

                    if (belt || pilaster)
                    {
                        albedo = new Color(0.84f, 0.79f, 0.70f) + new Color(grain * 0.5f, grain * 0.5f, grain * 0.5f);
                        h = 0.86f;
                    }
                    else if (inArchGlass && !mullion)
                    {
                        albedo = new Color(0.14f, 0.18f, 0.22f) * Mathf.Lerp(0.85f, 1.25f, ry);
                        h = 0.16f; smooth = 0.90f; metallic = 0.18f;
                        if (cellRand > 0.34f) em = new Color(1.0f, 0.84f, 0.52f) * Mathf.Lerp(0.5f, 1.0f, ((cellHash >> 10) & 255u) / 255f);
                    }
                    else if (inArchTrim)
                    {
                        albedo = new Color(0.88f, 0.84f, 0.76f); // 米白雕石拱券窗套
                        h = 0.82f;
                    }
                    else if (shutter)
                    {
                        bool louver = (py % 4) < 2;
                        albedo = louver ? new Color(0.18f, 0.34f, 0.25f) : new Color(0.12f, 0.24f, 0.17f);
                        h = louver ? 0.76f : 0.62f;
                    }
                    else { albedo = redBrick; }
                    break;
                }

                case 2: // 天津站枢纽：现代拉丝金属幕墙 + 全景宽带状玻璃 + 竖向钢肋
                {
                    bool spandrel = ry < 0.22f || ry > 0.88f;
                    bool steelFin = rx < 0.06f || rx > 0.94f || Mathf.Abs(rx - 0.50f) < 0.03f;
                    if (steelFin)
                    {
                        albedo = new Color(0.62f, 0.66f, 0.71f);
                        h = 0.88f; metallic = 0.55f; smooth = 0.52f;
                    }
                    else if (spandrel)
                    {
                        bool panelSeam = Mathf.Abs(ry - 0.11f) < 0.015f;
                        albedo = panelSeam ? new Color(0.38f, 0.42f, 0.47f) : new Color(0.56f, 0.60f, 0.66f) + new Color(grain * 0.4f, grain * 0.4f, grain * 0.4f);
                        h = panelSeam ? 0.50f : 0.72f; metallic = 0.40f; smooth = 0.45f;
                    }
                    else
                    {
                        // 宽景带状玻璃
                        albedo = new Color(0.18f, 0.27f, 0.36f) * Mathf.Lerp(0.85f, 1.25f, ry);
                        h = 0.22f; metallic = 0.30f; smooth = 0.92f;
                        if (cellRand > 0.28f) em = new Color(0.90f, 0.95f, 1.0f) * Mathf.Lerp(0.45f, 0.95f, ((cellHash >> 10) & 255u) / 255f);
                    }
                    break;
                }

                case 3: // 津塔 337m / 和平 CBD 现代全玻璃幕墙摩天楼
                {
                    bool spandrel = ry < 0.18f || ry > 0.92f;
                    bool mullionV = rx < 0.045f || rx > 0.955f || Mathf.Abs(rx - 0.50f) < 0.025f;
                    bool transomH = Mathf.Abs(ry - 0.72f) < 0.018f;

                    if (mullionV)
                    {
                        albedo = new Color(0.24f, 0.30f, 0.38f);
                        h = 0.86f; metallic = 0.65f; smooth = 0.55f;
                    }
                    else if (spandrel)
                    {
                        albedo = new Color(0.26f, 0.38f, 0.52f);
                        h = 0.64f; metallic = 0.48f; smooth = 0.76f;
                    }
                    else if (transomH)
                    {
                        albedo = new Color(0.20f, 0.26f, 0.34f);
                        h = 0.74f; metallic = 0.55f; smooth = 0.50f;
                    }
                    else
                    {
                        // 玻璃幕墙透出室内百叶窗/反射天空渐变
                        float blind = ((cellHash & 3u) == 0 && ry > 0.58f) ? 1.25f : 1.0f;
                        float skyGrad = Mathf.Lerp(0.75f, 1.28f, (ry - 0.18f) / 0.74f);
                        albedo = new Color(0.28f, 0.46f, 0.64f) * skyGrad * blind;
                        h = 0.26f; metallic = 0.45f; smooth = 0.94f;

                        // 写字楼夜间约 34% 办公区亮灯（深蓝反光玻璃幕墙衬托零星通明楼层与转角套间，杜绝整栋过曝发白）
                        bool officeSuiteLit = (cellRand > 0.68f) || ((row == 1 || row == 3) && col >= 2 && col <= 5 && cellRand > 0.45f);
                        if (officeSuiteLit)
                        {
                            float ceilingBar = ry > 0.72f ? 1.15f : Mathf.Lerp(0.45f, 0.88f, ry);
                            Color officeCol = (cellHash & 3u) == 0
                                ? new Color(1.00f, 0.86f, 0.62f) // 暖金办公间
                                : new Color(0.76f, 0.90f, 1.00f); // 冷白/浅青现代写字间
                            em = officeCol * ceilingBar * Mathf.Lerp(0.38f, 0.82f, ((cellHash >> 8) & 255u) / 255f);
                        }
                    }
                    break;
                }

                case 4: // 津湾广场 / 解放北路：百年欧式砂岩银行建筑（粗琢方石 + 古典高拱窗 + 壁柱檐口）
                {
                    bool stoneJointH = (py % 16) < 2;
                    bool stoneJointV = (((px + ((py / 16) % 2) * 16) % 32) < 2);
                    Color sandstone = new Color(0.78f, 0.71f, 0.57f) + new Color(grain, grain * 0.9f, grain * 0.7f);
                    if (stoneJointH || stoneJointV) { sandstone *= 0.84f; h = 0.52f; }
                    else h = 0.72f;

                    bool cornice = ry < 0.12f || ry > 0.90f;
                    bool pilaster = rx < 0.10f || rx > 0.90f;
                    bool pediment = rx > 0.18f && rx < 0.82f && ry >= 0.81f && ry <= 0.88f;
                    bool sill = rx > 0.18f && rx < 0.82f && ry >= 0.16f && ry <= 0.22f;
                    bool glass = rx > 0.23f && rx < 0.77f && ry > 0.22f && ry < 0.79f;
                    bool mullion = Mathf.Abs(rx - 0.50f) < 0.025f || Mathf.Abs(ry - 0.50f) < 0.024f;

                    if (cornice || pediment || sill)
                    {
                        albedo = new Color(0.86f, 0.80f, 0.67f);
                        h = 0.92f;
                    }
                    else if (pilaster)
                    {
                        bool flute = Mathf.Abs(rx - 0.05f) < 0.015f || Mathf.Abs(rx - 0.95f) < 0.015f;
                        albedo = flute ? new Color(0.70f, 0.64f, 0.51f) : new Color(0.83f, 0.77f, 0.64f);
                        h = flute ? 0.72f : 0.88f;
                    }
                    else if (glass && !mullion)
                    {
                        albedo = new Color(0.15f, 0.18f, 0.22f) * Mathf.Lerp(0.85f, 1.25f, ry);
                        h = 0.16f; smooth = 0.90f; metallic = 0.20f;
                        if (cellRand > 0.30f) em = new Color(1.0f, 0.82f, 0.44f) * Mathf.Lerp(0.55f, 1.0f, ((cellHash >> 10) & 255u) / 255f);
                    }
                    else { albedo = sandstone; }
                    break;
                }

                default: // Style 5：天津现代中高层商住楼（浅米灰涂料 + 玻璃阳台凹槽 + 空调百叶格）
                {
                    Color stucco = new Color(0.66f, 0.65f, 0.62f) + new Color(grain * 0.8f, grain * 0.8f, grain * 0.8f);
                    bool floorSlab = ry < 0.10f || ry > 0.92f;
                    bool isBalconyBay = (col % 2) == 0;

                    if (floorSlab)
                    {
                        albedo = new Color(0.54f, 0.55f, 0.57f);
                        h = 0.88f;
                    }
                    else if (isBalconyBay && rx > 0.12f && rx < 0.88f && ry >= 0.10f && ry < 0.44f)
                    {
                        // 玻璃护栏阳台
                        bool railTop = ry > 0.40f;
                        albedo = railTop ? new Color(0.32f, 0.35f, 0.38f) : new Color(0.34f, 0.45f, 0.52f);
                        h = railTop ? 0.85f : 0.76f;
                        smooth = railTop ? 0.45f : 0.84f;
                        metallic = railTop ? 0.45f : 0.15f;
                    }
                    else if (rx > 0.16f && rx < 0.84f && ry > (isBalconyBay ? 0.44f : 0.26f) && ry < 0.84f)
                    {
                        bool mullion = Mathf.Abs(rx - 0.50f) < 0.025f;
                        if (mullion) { albedo = new Color(0.28f, 0.30f, 0.33f); h = 0.52f; }
                        else
                        {
                            albedo = new Color(0.18f, 0.24f, 0.30f) * Mathf.Lerp(0.85f, 1.20f, ry);
                            h = 0.18f; smooth = 0.90f; metallic = 0.18f;
                            if (cellRand > 0.42f)
                            {
                                Color homeCol = (cellHash & 1u) == 0 ? new Color(1.0f, 0.88f, 0.66f) : new Color(0.92f, 0.96f, 1.0f);
                                em = homeCol * Mathf.Lerp(0.45f, 1.0f, ((cellHash >> 10) & 255u) / 255f);
                            }
                        }
                    }
                    else if (!isBalconyBay && rx > 0.84f && rx < 0.95f && ry > 0.22f && ry < 0.48f)
                    {
                        // 空调外机百叶格栅
                        bool slat = (py % 4) < 2;
                        albedo = slat ? new Color(0.45f, 0.46f, 0.48f) : new Color(0.24f, 0.25f, 0.27f);
                        h = slat ? 0.58f : 0.35f;
                    }
                    else { albedo = stucco; h = 0.68f; }
                    break;
                }
            }
        }

        // ── 3) 首层津门商业底商、银行石门与差异化招牌 PBR 贴图 (1024×256, 8 间差异化铺面) ──

        private static void GenerateStorefrontPBR(
            out Texture2D baseTex, out Texture2D normTex, out Texture2D metTex, out Texture2D emTex)
        {
            const int W = 1024;
            const int H = 256;
            const int bays = 8; // 每 24m 贴图对应 8 间各具特色的临街底商/银行门廊

            baseTex = new Texture2D(W, H, TextureFormat.RGB24, true);
            metTex = new Texture2D(W, H, TextureFormat.RGBA32, true);
            emTex = new Texture2D(W, H, TextureFormat.RGB24, true);

            var basePx = new Color[W * H];
            var metPx = new Color[W * H];
            var emPx = new Color[W * H];
            var height = new float[W * H];

            // 克制沉稳的天津商业街区招牌色系（暗红老字号、深墨绿咖啡、午夜蓝银行、古铜金商行、炭黑画廊、暖石门廊）
            Color[] signPalette =
            {
                new Color(0.24f, 0.25f, 0.28f), // 炭灰现代精品店
                new Color(0.56f, 0.14f, 0.14f), // 沉稳绛红老字号
                new Color(0.20f, 0.22f, 0.25f), // 银行花岗岩门楣（无彩盒）
                new Color(0.12f, 0.30f, 0.28f), // 墨绿复古咖啡馆
                new Color(0.14f, 0.20f, 0.34f), // 深藏蓝商业银行
                new Color(0.42f, 0.34f, 0.24f), // 砂岩拱门酒店入口
                new Color(0.62f, 0.44f, 0.16f), // 复古鎏金茶庄
                new Color(0.18f, 0.20f, 0.24f), // 暗钢玻璃展厅
            };

            int bayW = W / bays;
            for (int y = 0; y < H; y++)
            {
                float v = y / (float)H; // 0 = 地面, 1 = 4.2m 二层挑檐下沿
                for (int x = 0; x < W; x++)
                {
                    int bay = x / bayW;
                    float rx = (x % bayW) / (float)bayW;
                    uint pxH = Hash2(x, y);
                    float grain = ((pxH & 255u) / 255f - 0.5f) * 0.032f;

                    Color albedo;
                    Color em = Color.black;
                    float hVal = 0.65f;
                    float met = 0.06f;
                    float sm = 0.25f;

                    bool pillar = rx < 0.09f || rx > 0.91f;
                    bool isStoneBankBay = (bay == 2 || bay == 5);
                    bool isStripedAwning = (bay == 3 || bay == 6);

                    if (pillar)
                    {
                        bool rusticated = (y % 22) < 2;
                        Color stone = isStoneBankBay ? new Color(0.46f, 0.43f, 0.38f) : new Color(0.25f, 0.26f, 0.28f);
                        albedo = (rusticated ? stone * 0.80f : stone) + new Color(grain, grain, grain);
                        hVal = rusticated ? 0.62f : 0.88f;
                        sm = 0.32f;
                    }
                    else if (v < 0.14f)
                    {
                        albedo = new Color(0.18f, 0.19f, 0.21f) + new Color(grain, grain, grain);
                        hVal = 0.82f; sm = 0.42f;
                    }
                    else if (v >= 0.72f && v <= 0.93f)
                    {
                        if (isStoneBankBay)
                        {
                            // 欧式银行/酒店门廊石刻额枋（无花哨灯箱，质感高雅）
                            bool carve = v > 0.78f && v < 0.87f && rx > 0.24f && rx < 0.76f && ((x / 6) % 2 == 0);
                            albedo = new Color(0.54f, 0.50f, 0.43f) * (carve ? 1.12f : 1.0f) + new Color(grain, grain, grain);
                            hVal = carve ? 0.90f : 0.78f;
                            em = carve ? new Color(0.55f, 0.46f, 0.28f) * 0.35f : Color.black;
                        }
                        else if (isStripedAwning && v < 0.82f)
                        {
                            // 咖啡馆/老店条纹遮阳篷檐
                            bool stripe = ((x / 10) % 2) == 0;
                            albedo = stripe ? signPalette[bay] * 1.15f : new Color(0.84f, 0.80f, 0.72f);
                            hVal = 0.92f; sm = 0.15f;
                        }
                        else
                        {
                            Color signBg = signPalette[bay % signPalette.Length];
                            bool border = rx < 0.12f || rx > 0.88f || v < 0.74f || v > 0.91f;
                            bool glyphZone = v > 0.79f && v < 0.86f && rx > 0.26f && rx < 0.74f;
                            uint gh = Hash2(x / 5, bay * 13 + y / 5);
                            bool glyph = glyphZone && ((gh & 3u) != 0) && (((x / 4) % 3) != 0);

                            if (border) { albedo = signBg * 0.65f; hVal = 0.88f; sm = 0.42f; }
                            else if (glyph)
                            {
                                albedo = new Color(0.95f, 0.91f, 0.80f);
                                em = new Color(1.0f, 0.92f, 0.75f) * 0.85f;
                                hVal = 0.92f; sm = 0.60f;
                            }
                            else
                            {
                                albedo = signBg;
                                em = signBg * 0.32f;
                                hVal = 0.82f; sm = 0.50f;
                            }
                        }
                    }
                    else if (v >= 0.14f && v < 0.68f)
                    {
                        bool mullion = Mathf.Abs(rx - 0.50f) < 0.020f || Mathf.Abs(v - 0.65f) < 0.02f;
                        if (mullion)
                        {
                            albedo = new Color(0.18f, 0.20f, 0.22f);
                            hVal = 0.64f; met = 0.45f; sm = 0.55f;
                        }
                        else
                        {
                            // 差异化室内橱窗照明与陈列暗影层次
                            bool shopOpen = (bay != 7);
                            float depthGrad = Mathf.Lerp(0.70f, 1.15f, (v - 0.14f) / 0.54f);
                            Color interior = shopOpen
                                ? ((bay % 2 == 0) ? new Color(0.26f, 0.23f, 0.19f) : new Color(0.20f, 0.24f, 0.27f))
                                : new Color(0.11f, 0.13f, 0.16f);
                            albedo = interior * depthGrad;
                            hVal = 0.18f; met = 0.24f; sm = 0.92f;
                            if (shopOpen)
                            {
                                Color warmEm = (bay % 3 == 0) ? new Color(1.0f, 0.80f, 0.48f) : new Color(0.82f, 0.90f, 1.0f);
                                em = warmEm * (0.42f * depthGrad);
                            }
                        }
                    }
                    else
                    {
                        albedo = new Color(0.32f, 0.33f, 0.35f);
                        hVal = 0.86f; sm = 0.25f;
                    }

                    int idx = y * W + x;
                    basePx[idx] = albedo;
                    height[idx] = hVal;
                    metPx[idx] = new Color(met, met, met, sm);
                    emPx[idx] = em;
                }
            }

            baseTex.SetPixels(basePx);
            baseTex.Apply(true);
            metTex.SetPixels(metPx);
            metTex.Apply(true);
            emTex.SetPixels(emPx);
            emTex.Apply(true);
            normTex = HeightToNormalTexture(height, W, H, 2.6f);
        }

        // ── 4) 平屋顶防水卷材与红/灰坡屋顶瓦片贴图 ────────────────

        private static void GenerateFlatRoofPBR(out Texture2D baseTex, out Texture2D normTex)
        {
            const int S = 256;
            baseTex = new Texture2D(S, S, TextureFormat.RGB24, true);
            var px = new Color[S * S];
            var h = new float[S * S];

            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    uint hash = Hash2(x * 3, y * 5);
                    float n = ((hash & 255u) / 255f - 0.5f) * 0.06f;
                    bool seam = (x % 64) < 2 || (y % 64) < 2;
                    float v = (seam ? 0.26f : 0.35f) + n;
                    px[y * S + x] = new Color(v, v + 0.005f, v + 0.01f);
                    h[y * S + x] = seam ? 0.30f : 0.60f + n * 2.5f;
                }
            }
            baseTex.SetPixels(px);
            baseTex.Apply(true);
            normTex = HeightToNormalTexture(h, S, S, 1.8f);
        }

        private static void GenerateTiledRoofPBR(out Texture2D redTex, out Texture2D greyTex, out Texture2D normTex)
        {
            const int S = 256;
            redTex = new Texture2D(S, S, TextureFormat.RGB24, true);
            greyTex = new Texture2D(S, S, TextureFormat.RGB24, true);
            var redPx = new Color[S * S];
            var greyPx = new Color[S * S];
            var h = new float[S * S];

            for (int y = 0; y < S; y++)
            {
                float rowU = (y % 16) / 16f;
                int rowIdx = y / 16;
                for (int x = 0; x < S; x++)
                {
                    float colU = ((x + (rowIdx % 2) * 8) % 16) / 16f;
                    float wave = 0.5f + 0.5f * Mathf.Sin(colU * Mathf.PI * 2f);
                    float lip = rowU < 0.16f ? 0.72f : 1.0f;
                    uint hash = Hash2(x / 16, y / 16);
                    float tileVar = 0.90f + ((hash & 63u) / 63f) * 0.18f;

                    float shade = (0.82f + 0.24f * wave) * lip * tileVar;
                    redPx[y * S + x] = new Color(0.68f, 0.26f, 0.17f) * shade;
                    greyPx[y * S + x] = new Color(0.32f, 0.34f, 0.37f) * shade;
                    h[y * S + x] = wave * 0.55f + (rowU < 0.16f ? 0.10f : 0.40f);
                }
            }

            redTex.SetPixels(redPx);
            redTex.Apply(true);
            greyTex.SetPixels(greyPx);
            greyTex.Apply(true);
            normTex = HeightToNormalTexture(h, S, S, 3.6f);
        }

        // ── 通用工具：Sobel 高度图转切线空间法线贴图 ─────────────

        private static Texture2D HeightToNormalTexture(float[] height, int w, int h, float strength)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGB24, true);
            var px = new Color[w * h];

            for (int y = 0; y < h; y++)
            {
                int ym = (y - 1 + h) % h;
                int yp = (y + 1) % h;
                for (int x = 0; x < w; x++)
                {
                    int xm = (x - 1 + w) % w;
                    int xp = (x + 1) % w;

                    float tl = height[yp * w + xm];
                    float t  = height[yp * w + x];
                    float tr = height[yp * w + xp];
                    float l  = height[y  * w + xm];
                    float r  = height[y  * w + xp];
                    float bl = height[ym * w + xm];
                    float b  = height[ym * w + x];
                    float br = height[ym * w + xp];

                    float dX = (tr + 2f * r + br) - (tl + 2f * l + bl);
                    float dY = (tl + 2f * t + tr) - (bl + 2f * b + br);

                    Vector3 n = new Vector3(-dX * strength, -dY * strength, 1f).normalized;
                    px[y * w + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f);
                }
            }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        private static uint Hash2(int a, int b)
        {
            uint h = (uint)(a * 374761393) ^ (uint)(b * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
        }
    }
}

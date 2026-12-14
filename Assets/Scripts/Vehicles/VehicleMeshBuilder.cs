using System.Collections.Generic;
using UnityEngine;

namespace TianjinGTA
{
    /// <summary>
    /// 高精细程序化 3D 汽车与多辐合金轮毂建模器：
    /// 摒弃粗糙方块拼接，通过多截面斜坡车身放样、内收座舱 (Tumblehome)、立体 A/B/C 柱、
    /// 轮眉轮拱、前格栅/进气坝、保险杠、扩散器、双出排气管、后视镜、尾翼、防撞护杠与
    /// 20 边倒角轮胎 + 5 辐金属合金轮毂 + 刹车卡钳，为 6 种天津特色车型生成共享缓存的高精致三维网格。
    /// </summary>
    public static class VehicleMeshBuilder
    {
        // Body Submesh 槽位：
        // 0 = PrimaryPaint (高光金属漆车身)
        // 1 = SecondaryPaint (出租车双拼下裙 / 警车深蓝侧腰 / 街跑碳纤撞色件)
        // 2 = DarkTrim (黑色格栅 / 护杠 / 扩散器 / 轮眉 / 窗框 / 后视镜底座)
        // 3 = Chrome (镀铬饰条 / 排气管 / 车标 / 行李架)
        // 4 = Glass (深色高反光车窗玻璃 / 全景天幕)
        // 5 = Plate (中国蓝牌/新能源绿牌/警用白牌底板)
        public const int SubPrimary = 0;
        public const int SubSecondary = 1;
        public const int SubDarkTrim = 2;
        public const int SubChrome = 3;
        public const int SubGlass = 4;
        public const int SubPlate = 5;
        public const int BodySubmeshCount = 6;

        // Wheel Submesh 槽位：
        // 0 = RubberTire (哑光橡胶胎面胎壁)
        // 1 = AlloyRim (高光金属 5 辐合金轮毂)
        // 2 = CaliperAccent (刹车卡钳 / 中心盖点缀)
        public const int WheelSubTire = 0;
        public const int WheelSubRim = 1;
        public const int WheelSubCaliper = 2;

        private static readonly Dictionary<VehicleKind, Mesh> CachedBodyMeshes = new Dictionary<VehicleKind, Mesh>();
        private static readonly Dictionary<int, Mesh> CachedWheelMeshes = new Dictionary<int, Mesh>();

        private struct SliceProfile
        {
            public float Z;
            public float HalfWBottom;
            public float HalfWMid;
            public float HalfWTop;
            public float YBottom;
            public float YMid;
            public float YTop;
            public int LowerSubmesh;
            public int UpperSubmesh;
        }

        private class SubmeshBuilder
        {
            private readonly List<Vector3> _verts = new List<Vector3>(1024);
            private readonly List<Vector2> _uvs = new List<Vector2>(1024);
            private readonly List<int>[] _tris;

            public SubmeshBuilder(int submeshCount)
            {
                _tris = new List<int>[submeshCount];
                for (int i = 0; i < submeshCount; i++)
                    _tris[i] = new List<int>(512);
            }

            /// <summary>自动校验 Unity 左手系外法线朝向，确保绝无内翻反面三角形。</summary>
            public void AddQuadOutward(int sub, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 outwardHint)
            {
                Vector3 n = Vector3.Cross(p1 - p0, p2 - p0);
                if (n.sqrMagnitude < 1e-10f)
                    n = Vector3.Cross(p2 - p0, p3 - p0);

                bool flip = Vector3.Dot(n, outwardHint) < 0f;
                int b = _verts.Count;
                _verts.Add(p0); _verts.Add(p1); _verts.Add(p2); _verts.Add(p3);
                _uvs.Add(new Vector2(0f, 0f)); _uvs.Add(new Vector2(1f, 0f));
                _uvs.Add(new Vector2(1f, 1f)); _uvs.Add(new Vector2(0f, 1f));

                var t = _tris[sub];
                if (!flip)
                {
                    t.Add(b); t.Add(b + 1); t.Add(b + 2);
                    t.Add(b); t.Add(b + 2); t.Add(b + 3);
                }
                else
                {
                    t.Add(b); t.Add(b + 2); t.Add(b + 1);
                    t.Add(b); t.Add(b + 3); t.Add(b + 2);
                }
            }

            public void AddTriOutward(int sub, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 outwardHint)
            {
                Vector3 n = Vector3.Cross(p1 - p0, p2 - p0);
                bool flip = Vector3.Dot(n, outwardHint) < 0f;
                int b = _verts.Count;
                _verts.Add(p0); _verts.Add(p1); _verts.Add(p2);
                _uvs.Add(Vector2.zero); _uvs.Add(Vector2.right); _uvs.Add(Vector2.up);
                var t = _tris[sub];
                if (!flip) { t.Add(b); t.Add(b + 1); t.Add(b + 2); }
                else { t.Add(b); t.Add(b + 2); t.Add(b + 1); }
            }

            public void AddBox(int sub, Vector3 center, Vector3 size, Quaternion rot)
            {
                Vector3 hx = rot * new Vector3(size.x * 0.5f, 0f, 0f);
                Vector3 hy = rot * new Vector3(0f, size.y * 0.5f, 0f);
                Vector3 hz = rot * new Vector3(0f, 0f, size.z * 0.5f);

                Vector3 nnn = center - hx - hy - hz;
                Vector3 pnn = center + hx - hy - hz;
                Vector3 pnp = center + hx - hy + hz;
                Vector3 nnp = center - hx - hy + hz;
                Vector3 npn = center - hx + hy - hz;
                Vector3 ppn = center + hx + hy - hz;
                Vector3 ppp = center + hx + hy + hz;
                Vector3 npp = center - hx + hy + hz;

                AddQuadOutward(sub, nnn, pnn, ppn, npn, -hz);
                AddQuadOutward(sub, pnp, nnp, npp, ppp,  hz);
                AddQuadOutward(sub, nnp, nnn, npn, npp, -hx);
                AddQuadOutward(sub, pnn, pnp, ppp, ppn,  hx);
                AddQuadOutward(sub, npn, ppn, ppp, npp,  hy);
                AddQuadOutward(sub, nnp, pnp, pnn, nnn, -hy);
            }

            public void AddBox(int sub, Vector3 center, Vector3 size)
            {
                AddBox(sub, center, size, Quaternion.identity);
            }

            /// <summary>斜坡梯台体（前后面尺寸与高度可独立变化，完美构造前挡风/尾翼/座舱/后视镜）。</summary>
            public void AddFrustumZ(int sub,
                float z0, float y0Bot, float y0Top, float w0Bot, float w0Top,
                float z1, float y1Bot, float y1Top, float w1Bot, float w1Top,
                bool capBack = true, bool capFront = true, bool capBottom = false)
            {
                Vector3 bl0 = new Vector3(-w0Bot, y0Bot, z0);
                Vector3 br0 = new Vector3( w0Bot, y0Bot, z0);
                Vector3 tr0 = new Vector3( w0Top, y0Top, z0);
                Vector3 tl0 = new Vector3(-w0Top, y0Top, z0);

                Vector3 bl1 = new Vector3(-w1Bot, y1Bot, z1);
                Vector3 br1 = new Vector3( w1Bot, y1Bot, z1);
                Vector3 tr1 = new Vector3( w1Top, y1Top, z1);
                Vector3 tl1 = new Vector3(-w1Top, y1Top, z1);

                AddQuadOutward(sub, tl0, tr0, tr1, tl1, Vector3.up);
                AddQuadOutward(sub, br0, tr0, tr1, br1, Vector3.right);
                AddQuadOutward(sub, bl0, tl0, tl1, bl1, Vector3.left);
                if (capBottom) AddQuadOutward(sub, bl0, br0, br1, bl1, Vector3.down);
                if (capBack) AddQuadOutward(sub, bl0, br0, tr0, tl0, Vector3.back);
                if (capFront) AddQuadOutward(sub, bl1, br1, tr1, tl1, Vector3.forward);
            }

            public void AddBeam(int sub, Vector3 a, Vector3 b, float wx, float wy)
            {
                Vector3 d = b - a;
                float len = d.magnitude;
                if (len < 1e-4f) return;
                Vector3 fwd = d / len;
                Vector3 up = Mathf.Abs(Vector3.Dot(fwd, Vector3.up)) > 0.95f ? Vector3.right : Vector3.up;
                AddBox(sub, (a + b) * 0.5f, new Vector3(wx, wy, len), Quaternion.LookRotation(fwd, up));
            }

            public void AddCylinderX(int sub, Vector3 center, float radius, float width, int segs)
            {
                float hx = width * 0.5f;
                for (int i = 0; i < segs; i++)
                {
                    float a0 = i / (float)segs * Mathf.PI * 2f;
                    float a1 = (i + 1) / (float)segs * Mathf.PI * 2f;
                    float c0 = Mathf.Cos(a0), s0 = Mathf.Sin(a0);
                    float c1 = Mathf.Cos(a1), s1 = Mathf.Sin(a1);
                    Vector3 outDir = new Vector3(0f, (s0 + s1) * 0.5f, (c0 + c1) * 0.5f);

                    Vector3 l0 = center + new Vector3(-hx, s0 * radius, c0 * radius);
                    Vector3 l1 = center + new Vector3(-hx, s1 * radius, c1 * radius);
                    Vector3 r0 = center + new Vector3( hx, s0 * radius, c0 * radius);
                    Vector3 r1 = center + new Vector3( hx, s1 * radius, c1 * radius);

                    AddQuadOutward(sub, l0, l1, r1, r0, outDir);
                    AddTriOutward(sub, center + new Vector3(-hx, 0f, 0f), l0, l1, Vector3.left);
                    AddTriOutward(sub, center + new Vector3( hx, 0f, 0f), r0, r1, Vector3.right);
                }
            }

            public void AddCylinderZ(int sub, Vector3 center, float radius, float length, int segs)
            {
                float hz = length * 0.5f;
                for (int i = 0; i < segs; i++)
                {
                    float a0 = i / (float)segs * Mathf.PI * 2f;
                    float a1 = (i + 1) / (float)segs * Mathf.PI * 2f;
                    float c0 = Mathf.Cos(a0), s0 = Mathf.Sin(a0);
                    float c1 = Mathf.Cos(a1), s1 = Mathf.Sin(a1);
                    Vector3 outDir = new Vector3((c0 + c1) * 0.5f, (s0 + s1) * 0.5f, 0f);

                    Vector3 b0 = center + new Vector3(c0 * radius, s0 * radius, -hz);
                    Vector3 b1 = center + new Vector3(c1 * radius, s1 * radius, -hz);
                    Vector3 f0 = center + new Vector3(c0 * radius, s0 * radius,  hz);
                    Vector3 f1 = center + new Vector3(c1 * radius, s1 * radius,  hz);

                    AddQuadOutward(sub, b0, b1, f1, f0, outDir);
                    AddTriOutward(sub, center + new Vector3(0f, 0f, -hz), b0, b1, Vector3.back);
                    AddTriOutward(sub, center + new Vector3(0f, 0f,  hz), f0, f1, Vector3.forward);
                }
            }

            public Mesh Build(string meshName)
            {
                var mesh = new Mesh { name = meshName };
                mesh.SetVertices(_verts);
                mesh.SetUVs(0, _uvs);
                mesh.subMeshCount = _tris.Length;
                for (int i = 0; i < _tris.Length; i++)
                    mesh.SetTriangles(_tris[i], i);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        public static Mesh GetOrBuildBodyMesh(VehicleKind kind)
        {
            if (Application.isPlaying && CachedBodyMeshes.TryGetValue(kind, out var cached) && cached != null)
                return cached;

            var mesh = BuildBodyMeshInternal(kind);
            if (Application.isPlaying)
                CachedBodyMeshes[kind] = mesh;
            return mesh;
        }

        public static Mesh GetOrBuildWheelMesh(bool rightSide, bool sportRim)
        {
            int key = (rightSide ? 1 : 0) | (sportRim ? 2 : 0);
            if (Application.isPlaying && CachedWheelMeshes.TryGetValue(key, out var cached) && cached != null)
                return cached;

            var mesh = BuildWheelMeshInternal(rightSide, sportRim);
            if (Application.isPlaying)
                CachedWheelMeshes[key] = mesh;
            return mesh;
        }

        // ── 精细 3D 雕塑车身网格生成 ─────────────────────────────

        private static Mesh BuildBodyMeshInternal(VehicleKind kind)
        {
            var mb = new SubmeshBuilder(BodySubmeshCount);
            bool twoToneLower = (kind == VehicleKind.TianjinTaxi || kind == VehicleKind.PoliceCruiser);
            int lowSub = twoToneLower ? SubSecondary : SubPrimary;
            int rockSub = (kind == VehicleKind.UrbanSUV || kind == VehicleKind.CityVan) ? SubDarkTrim : lowSub;

            // 1) 按车型定制多段纵向放样剖面（在前后轮拱区域自动向内收缩形成真实凹陷轮窝，绝不穿模车轮！）
            SliceProfile[] slices = GetChassisSlices(kind, lowSub, rockSub);
            LoftChassis(mb, slices);

            // 2) 座舱温室（真实前后倾斜挡风玻璃、侧窗玻璃、内收车顶与立体 A/B/C 柱）
            BuildGreenhouseAndPillars(mb, kind);

            // 3) 四轮立体轮眉轮拱 + 深色轮窝内衬（清晰勾勒轮窝与宽体肌肉感）
            BuildWheelArchFenders(mb, kind);

            // 4) 前进气格栅、保险杠、扩散器、双出排气管、车牌、后视镜与专属外观件
            BuildExteriorHardware(mb, kind);

            return mb.Build($"SculptedBody_{kind}");
        }

        private static SliceProfile[] GetChassisSlices(VehicleKind kind, int lowSub, int rockSub)
        {
            // 注意：车轮位于 z = -1.32 和 z = +1.40（半径 0.36m，占据 z∈[-1.70,-0.94] 和 [1.02,1.78]，外缘 x=±1.00m）。
            // 下半部车体在轮拱区向内收至 HalfWBottom/HalfWMid = 0.68m（高过轮顶 y=0.78m 后再外扩为宽体翼子板），
            // 从根源彻底避免任何车身折面穿入 5 辐合金轮毂，同时形成极具层次的立体轮窝凹腔！
            switch (kind)
            {
                case VehicleKind.PlayerSport:
                    return new[]
                    {
                        new SliceProfile { Z = -2.22f, YBottom = 0.30f, YMid = 0.68f, YTop = 0.90f, HalfWBottom = 0.86f, HalfWMid = 0.96f, HalfWTop = 0.86f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z = -1.80f, YBottom = 0.26f, YMid = 0.72f, YTop = 0.96f, HalfWBottom = 0.90f, HalfWMid = 1.00f, HalfWTop = 0.90f, LowerSubmesh = SubPrimary, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z = -1.66f, YBottom = 0.32f, YMid = 0.78f, YTop = 0.97f, HalfWBottom = 0.66f, HalfWMid = 0.98f, HalfWTop = 0.91f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z = -0.96f, YBottom = 0.32f, YMid = 0.78f, YTop = 0.96f, HalfWBottom = 0.66f, HalfWMid = 0.98f, HalfWTop = 0.90f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z = -0.82f, YBottom = 0.24f, YMid = 0.62f, YTop = 0.94f, HalfWBottom = 0.92f, HalfWMid = 0.99f, HalfWTop = 0.89f, LowerSubmesh = SubPrimary, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  0.86f, YBottom = 0.24f, YMid = 0.62f, YTop = 0.92f, HalfWBottom = 0.92f, HalfWMid = 0.99f, HalfWTop = 0.89f, LowerSubmesh = SubPrimary, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  1.00f, YBottom = 0.32f, YMid = 0.78f, YTop = 0.90f, HalfWBottom = 0.66f, HalfWMid = 0.98f, HalfWTop = 0.88f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  1.76f, YBottom = 0.32f, YMid = 0.76f, YTop = 0.84f, HalfWBottom = 0.66f, HalfWMid = 0.96f, HalfWTop = 0.85f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  1.92f, YBottom = 0.25f, YMid = 0.60f, YTop = 0.78f, HalfWBottom = 0.90f, HalfWMid = 0.95f, HalfWTop = 0.82f, LowerSubmesh = SubPrimary, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  2.26f, YBottom = 0.26f, YMid = 0.50f, YTop = 0.66f, HalfWBottom = 0.82f, HalfWMid = 0.86f, HalfWTop = 0.74f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                    };

                case VehicleKind.UrbanSUV:
                    return new[]
                    {
                        new SliceProfile { Z = -2.26f, YBottom = 0.36f, YMid = 0.76f, YTop = 1.08f, HalfWBottom = 0.90f, HalfWMid = 0.98f, HalfWTop = 0.92f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z = -1.80f, YBottom = 0.34f, YMid = 0.78f, YTop = 1.10f, HalfWBottom = 0.93f, HalfWMid = 1.00f, HalfWTop = 0.94f, LowerSubmesh = rockSub, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z = -1.66f, YBottom = 0.36f, YMid = 0.82f, YTop = 1.10f, HalfWBottom = 0.66f, HalfWMid = 0.98f, HalfWTop = 0.94f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z = -0.96f, YBottom = 0.36f, YMid = 0.82f, YTop = 1.10f, HalfWBottom = 0.66f, HalfWMid = 0.98f, HalfWTop = 0.94f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z = -0.82f, YBottom = 0.32f, YMid = 0.70f, YTop = 1.09f, HalfWBottom = 0.94f, HalfWMid = 1.00f, HalfWTop = 0.94f, LowerSubmesh = rockSub, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  0.86f, YBottom = 0.32f, YMid = 0.70f, YTop = 1.08f, HalfWBottom = 0.94f, HalfWMid = 1.00f, HalfWTop = 0.93f, LowerSubmesh = rockSub, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  1.00f, YBottom = 0.36f, YMid = 0.82f, YTop = 1.06f, HalfWBottom = 0.66f, HalfWMid = 0.98f, HalfWTop = 0.92f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  1.76f, YBottom = 0.36f, YMid = 0.80f, YTop = 1.02f, HalfWBottom = 0.66f, HalfWMid = 0.96f, HalfWTop = 0.89f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  1.94f, YBottom = 0.34f, YMid = 0.72f, YTop = 0.99f, HalfWBottom = 0.91f, HalfWMid = 0.96f, HalfWTop = 0.87f, LowerSubmesh = rockSub, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  2.28f, YBottom = 0.38f, YMid = 0.68f, YTop = 0.90f, HalfWBottom = 0.84f, HalfWMid = 0.89f, HalfWTop = 0.80f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                    };

                case VehicleKind.CityVan:
                    return new[]
                    {
                        new SliceProfile { Z = -2.26f, YBottom = 0.32f, YMid = 0.78f, YTop = 1.12f, HalfWBottom = 0.88f, HalfWMid = 0.95f, HalfWTop = 0.92f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z = -1.78f, YBottom = 0.30f, YMid = 0.78f, YTop = 1.14f, HalfWBottom = 0.91f, HalfWMid = 0.96f, HalfWTop = 0.93f, LowerSubmesh = SubPrimary, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z = -1.66f, YBottom = 0.34f, YMid = 0.82f, YTop = 1.14f, HalfWBottom = 0.66f, HalfWMid = 0.95f, HalfWTop = 0.93f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z = -0.96f, YBottom = 0.34f, YMid = 0.82f, YTop = 1.14f, HalfWBottom = 0.66f, HalfWMid = 0.95f, HalfWTop = 0.93f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z = -0.82f, YBottom = 0.30f, YMid = 0.74f, YTop = 1.13f, HalfWBottom = 0.91f, HalfWMid = 0.96f, HalfWTop = 0.93f, LowerSubmesh = SubPrimary, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  0.86f, YBottom = 0.30f, YMid = 0.74f, YTop = 1.12f, HalfWBottom = 0.91f, HalfWMid = 0.96f, HalfWTop = 0.93f, LowerSubmesh = SubPrimary, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  1.00f, YBottom = 0.34f, YMid = 0.82f, YTop = 1.10f, HalfWBottom = 0.66f, HalfWMid = 0.95f, HalfWTop = 0.92f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  1.76f, YBottom = 0.34f, YMid = 0.78f, YTop = 1.04f, HalfWBottom = 0.66f, HalfWMid = 0.93f, HalfWTop = 0.88f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  1.92f, YBottom = 0.32f, YMid = 0.70f, YTop = 0.98f, HalfWBottom = 0.89f, HalfWMid = 0.93f, HalfWTop = 0.87f, LowerSubmesh = SubPrimary, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  2.22f, YBottom = 0.34f, YMid = 0.64f, YTop = 0.88f, HalfWBottom = 0.82f, HalfWMid = 0.88f, HalfWTop = 0.82f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                    };

                default: // TianjinTaxi / RideShareEV / PoliceCruiser 现代三厢/溜背轿车
                    float noseDrop = kind == VehicleKind.RideShareEV ? 0.74f : 0.80f;
                    return new[]
                    {
                        new SliceProfile { Z = -2.22f, YBottom = 0.30f, YMid = 0.68f, YTop = 0.96f, HalfWBottom = 0.86f, HalfWMid = 0.93f, HalfWTop = 0.86f, LowerSubmesh = lowSub, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z = -1.80f, YBottom = 0.28f, YMid = 0.72f, YTop = 1.00f, HalfWBottom = 0.91f, HalfWMid = 0.97f, HalfWTop = 0.90f, LowerSubmesh = lowSub, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z = -1.66f, YBottom = 0.32f, YMid = 0.79f, YTop = 1.00f, HalfWBottom = 0.66f, HalfWMid = 0.96f, HalfWTop = 0.90f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z = -0.96f, YBottom = 0.32f, YMid = 0.79f, YTop = 1.00f, HalfWBottom = 0.66f, HalfWMid = 0.96f, HalfWTop = 0.90f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z = -0.82f, YBottom = 0.27f, YMid = 0.64f, YTop = 0.99f, HalfWBottom = 0.92f, HalfWMid = 0.98f, HalfWTop = 0.90f, LowerSubmesh = lowSub, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  0.86f, YBottom = 0.27f, YMid = 0.64f, YTop = 0.97f, HalfWBottom = 0.92f, HalfWMid = 0.98f, HalfWTop = 0.90f, LowerSubmesh = lowSub, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  1.00f, YBottom = 0.32f, YMid = 0.79f, YTop = 0.95f, HalfWBottom = 0.66f, HalfWMid = 0.96f, HalfWTop = 0.89f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  1.76f, YBottom = 0.32f, YMid = 0.77f, YTop = 0.90f, HalfWBottom = 0.66f, HalfWMid = 0.94f, HalfWTop = 0.86f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  1.94f, YBottom = 0.28f, YMid = 0.62f, YTop = noseDrop + 0.08f, HalfWBottom = 0.89f, HalfWMid = 0.94f, HalfWTop = 0.84f, LowerSubmesh = lowSub, UpperSubmesh = SubPrimary },
                        new SliceProfile { Z =  2.24f, YBottom = 0.30f, YMid = 0.55f, YTop = noseDrop, HalfWBottom = 0.80f, HalfWMid = 0.85f, HalfWTop = 0.74f, LowerSubmesh = SubDarkTrim, UpperSubmesh = SubPrimary },
                    };
            }
        }

        private static void LoftChassis(SubmeshBuilder mb, SliceProfile[] s)
        {
            for (int i = 0; i < s.Length - 1; i++)
            {
                var a = s[i];
                var b = s[i + 1];

                Vector3 aBL = new Vector3(-a.HalfWBottom, a.YBottom, a.Z);
                Vector3 aBR = new Vector3( a.HalfWBottom, a.YBottom, a.Z);
                Vector3 aML = new Vector3(-a.HalfWMid,    a.YMid,    a.Z);
                Vector3 aMR = new Vector3( a.HalfWMid,    a.YMid,    a.Z);
                Vector3 aTL = new Vector3(-a.HalfWTop,    a.YTop,    a.Z);
                Vector3 aTR = new Vector3( a.HalfWTop,    a.YTop,    a.Z);

                Vector3 bBL = new Vector3(-b.HalfWBottom, b.YBottom, b.Z);
                Vector3 bBR = new Vector3( b.HalfWBottom, b.YBottom, b.Z);
                Vector3 bML = new Vector3(-b.HalfWMid,    b.YMid,    b.Z);
                Vector3 bMR = new Vector3( b.HalfWMid,    b.YMid,    b.Z);
                Vector3 bTL = new Vector3(-b.HalfWTop,    b.YTop,    b.Z);
                Vector3 bTR = new Vector3( b.HalfWTop,    b.YTop,    b.Z);

                int lSub = a.LowerSubmesh;
                int uSub = a.UpperSubmesh;

                // 车底盘（黑色底护板）
                mb.AddQuadOutward(SubDarkTrim, aBL, aBR, bBR, bBL, Vector3.down);
                // 两侧下裙折面
                mb.AddQuadOutward(lSub, aBL, aML, bML, bBL, Vector3.left);
                mb.AddQuadOutward(lSub, aBR, aMR, bMR, bBR, Vector3.right);
                // 两侧腰线肩部折面
                mb.AddQuadOutward(uSub, aML, aTL, bTL, bML, new Vector3(-1f, 0.25f, 0f));
                mb.AddQuadOutward(uSub, aMR, aTR, bTR, bMR, new Vector3( 1f, 0.25f, 0f));
                // 顶面（机盖/后备箱盖）
                mb.AddQuadOutward(uSub, aTL, aTR, bTR, bTL, Vector3.up);
            }

            // 车尾端面与车头端面封口
            var back = s[0];
            mb.AddQuadOutward(back.LowerSubmesh,
                new Vector3(-back.HalfWBottom, back.YBottom, back.Z),
                new Vector3( back.HalfWBottom, back.YBottom, back.Z),
                new Vector3( back.HalfWMid,    back.YMid,    back.Z),
                new Vector3(-back.HalfWMid,    back.YMid,    back.Z), Vector3.back);
            mb.AddQuadOutward(back.UpperSubmesh,
                new Vector3(-back.HalfWMid, back.YMid, back.Z),
                new Vector3( back.HalfWMid, back.YMid, back.Z),
                new Vector3( back.HalfWTop, back.YTop, back.Z),
                new Vector3(-back.HalfWTop, back.YTop, back.Z), Vector3.back);

            var front = s[s.Length - 1];
            mb.AddQuadOutward(front.LowerSubmesh,
                new Vector3(-front.HalfWBottom, front.YBottom, front.Z),
                new Vector3( front.HalfWBottom, front.YBottom, front.Z),
                new Vector3( front.HalfWMid,    front.YMid,    front.Z),
                new Vector3(-front.HalfWMid,    front.YMid,    front.Z), Vector3.forward);
            mb.AddQuadOutward(front.UpperSubmesh,
                new Vector3(-front.HalfWMid, front.YMid, front.Z),
                new Vector3( front.HalfWMid, front.YMid, front.Z),
                new Vector3( front.HalfWTop, front.YTop, front.Z),
                new Vector3(-front.HalfWTop, front.YTop, front.Z), Vector3.forward);
        }

        private static void BuildGreenhouseAndPillars(SubmeshBuilder mb, VehicleKind kind)
        {
            float baseY, roofY, zRearBot, zRearTop, zFrontTop, zFrontBot, wBot, wTop;
            bool panoramicRoof = false;

            switch (kind)
            {
                case VehicleKind.PlayerSport:
                    baseY = 0.91f; roofY = 1.35f;
                    zRearBot = -1.56f; zRearTop = -0.86f; zFrontTop = 0.14f; zFrontBot = 0.86f;
                    wBot = 0.86f; wTop = 0.65f;
                    panoramicRoof = true;
                    break;
                case VehicleKind.UrbanSUV:
                    baseY = 1.07f; roofY = 1.72f;
                    zRearBot = -2.02f; zRearTop = -1.72f; zFrontTop = 0.44f; zFrontBot = 0.96f;
                    wBot = 0.91f; wTop = 0.74f;
                    break;
                case VehicleKind.CityVan:
                    baseY = 1.08f; roofY = 1.88f;
                    zRearBot = -2.12f; zRearTop = -1.98f; zFrontTop = 1.24f; zFrontBot = 1.72f;
                    wBot = 0.91f; wTop = 0.80f;
                    break;
                case VehicleKind.RideShareEV:
                    baseY = 0.96f; roofY = 1.44f;
                    zRearBot = -1.62f; zRearTop = -0.96f; zFrontTop = 0.28f; zFrontBot = 0.96f;
                    wBot = 0.87f; wTop = 0.68f;
                    panoramicRoof = true;
                    break;
                default: // TianjinTaxi / PoliceCruiser
                    baseY = 0.97f; roofY = 1.49f;
                    zRearBot = -1.44f; zRearTop = -0.98f; zFrontTop = 0.34f; zFrontBot = 0.92f;
                    wBot = 0.87f; wTop = 0.69f;
                    break;
            }

            // 1) 内凹高反光玻璃温室核（前后倾斜风挡 + 两侧收窄玻璃）
            Vector3 gRBL = new Vector3(-wBot, baseY, zRearBot);
            Vector3 gRBR = new Vector3( wBot, baseY, zRearBot);
            Vector3 gFBL = new Vector3(-wBot, baseY, zFrontBot);
            Vector3 gFBR = new Vector3( wBot, baseY, zFrontBot);

            Vector3 gRTL = new Vector3(-wTop, roofY - 0.04f, zRearTop);
            Vector3 gRTR = new Vector3( wTop, roofY - 0.04f, zRearTop);
            Vector3 gFTL = new Vector3(-wTop, roofY - 0.04f, zFrontTop);
            Vector3 gFTR = new Vector3( wTop, roofY - 0.04f, zFrontTop);

            // 前风挡玻璃、后风挡玻璃、左右侧车窗玻璃
            mb.AddQuadOutward(SubGlass, gFBL, gFBR, gFTR, gFTL, new Vector3(0f, 0.5f, 1f));
            mb.AddQuadOutward(SubGlass, gRBL, gRBR, gRTR, gRTL, new Vector3(0f, 0.5f, -1f));
            mb.AddQuadOutward(SubGlass, gRBL, gFBL, gFTL, gRTL, new Vector3(-1f, 0.35f, 0f));
            mb.AddQuadOutward(SubGlass, gRBR, gFBR, gFTR, gRTR, new Vector3( 1f, 0.35f, 0f));

            // 2) 雕塑车顶盖板（带微拱厚度与全景天窗黑玻璃顶）
            mb.AddFrustumZ(SubPrimary,
                zRearTop - 0.04f, roofY - 0.05f, roofY + 0.03f, wTop + 0.025f, wTop - 0.04f,
                zFrontTop + 0.04f, roofY - 0.05f, roofY + 0.03f, wTop + 0.025f, wTop - 0.04f,
                capBack: true, capFront: true, capBottom: false);

            if (panoramicRoof)
            {
                mb.AddBox(SubGlass,
                    new Vector3(0f, roofY + 0.032f, (zRearTop + zFrontTop) * 0.5f),
                    new Vector3((wTop - 0.12f) * 2f, 0.018f, (zFrontTop - zRearTop) * 0.78f));
            }

            // 3) 立体车漆 A 柱、C 柱与深色 B 柱（把玻璃清晰分割为前挡/侧窗/后挡，彻底告别塑料整块黑盒）
            for (int lr = -1; lr <= 1; lr += 2)
            {
                float s = lr;
                // A 柱（前风挡立柱）
                mb.AddBeam(SubPrimary,
                    new Vector3(s * (wBot - 0.01f), baseY, zFrontBot - 0.02f),
                    new Vector3(s * (wTop + 0.01f), roofY - 0.02f, zFrontTop + 0.02f), 0.075f, 0.075f);

                // C 柱（后风挡立柱，宽厚车漆柱面）
                float cThick = kind == VehicleKind.CityVan ? 0.16f : 0.13f;
                mb.AddBeam(SubPrimary,
                    new Vector3(s * (wBot - 0.01f), baseY, zRearBot + 0.04f),
                    new Vector3(s * (wTop + 0.01f), roofY - 0.02f, zRearTop - 0.02f), 0.085f, cThick);

                // B 柱（中立柱，深黑哑光窗框）
                float bZ = Mathf.Lerp(zRearBot, zFrontBot, 0.52f);
                float bTopZ = Mathf.Lerp(zRearTop, zFrontTop, 0.52f);
                mb.AddBeam(SubDarkTrim,
                    new Vector3(s * (wBot + 0.005f), baseY, bZ),
                    new Vector3(s * (wTop + 0.005f), roofY - 0.04f, bTopZ), 0.055f, 0.10f);

                // SUV/厢货额外 D 柱或中后柱
                if (kind == VehicleKind.UrbanSUV || kind == VehicleKind.CityVan)
                {
                    float dZ = Mathf.Lerp(zRearBot, zFrontBot, 0.24f);
                    float dTopZ = Mathf.Lerp(zRearTop, zFrontTop, 0.24f);
                    mb.AddBeam(SubDarkTrim,
                        new Vector3(s * (wBot + 0.005f), baseY, dZ),
                        new Vector3(s * (wTop + 0.005f), roofY - 0.04f, dTopZ), 0.055f, 0.11f);
                }

                // 车窗下沿镀铬/黑色水切亮条
                int trimSub = (kind == VehicleKind.PlayerSport || kind == VehicleKind.CityVan) ? SubDarkTrim : SubChrome;
                mb.AddBox(trimSub,
                    new Vector3(s * (wBot + 0.015f), baseY + 0.015f, (zRearBot + zFrontBot) * 0.5f),
                    new Vector3(0.03f, 0.035f, zFrontBot - zRearBot - 0.08f));

                // 车门拉手（前后各一）
                int handleSub = kind == VehicleKind.RideShareEV ? SubDarkTrim : SubChrome;
                mb.AddBox(handleSub, new Vector3(s * (wBot + 0.105f), baseY - 0.11f, bZ + 0.24f), new Vector3(0.045f, 0.045f, 0.18f));
                if (kind != VehicleKind.PlayerSport)
                    mb.AddBox(handleSub, new Vector3(s * (wBot + 0.105f), baseY - 0.11f, bZ - 0.58f), new Vector3(0.045f, 0.045f, 0.18f));
            }

            // 4) 货车侧板盲窗加强筋（厢货后半段为实体车漆货箱）
            if (kind == VehicleKind.CityVan)
            {
                for (int lr = -1; lr <= 1; lr += 2)
                {
                    mb.AddQuadOutward(SubPrimary,
                        new Vector3(lr * (wBot + 0.015f), baseY, zRearBot + 0.06f),
                        new Vector3(lr * (wBot + 0.015f), baseY, 0.35f),
                        new Vector3(lr * (wTop + 0.015f), roofY - 0.05f, 0.35f),
                        new Vector3(lr * (wTop + 0.015f), roofY - 0.05f, zRearTop - 0.04f),
                        new Vector3(lr, 0.1f, 0f));
                }
            }
        }

        private static void BuildWheelArchFenders(SubmeshBuilder mb, VehicleKind kind)
        {
            float[] wheelZ = { 1.40f, -1.32f };
            float archX = (kind == VehicleKind.PlayerSport || kind == VehicleKind.UrbanSUV) ? 0.975f : 0.955f;
            int archSub = (kind == VehicleKind.UrbanSUV || kind == VehicleKind.CityVan) ? SubDarkTrim : SubPrimary;
            float archR = 0.435f;
            float centerY = 0.365f;
            const int segs = 10;

            for (int w = 0; w < 2; w++)
            {
                float wz = wheelZ[w];
                for (int lr = -1; lr <= 1; lr += 2)
                {
                    // 10 段平滑贴合圆弧外扩轮眉（自然包覆凹陷轮窝上缘，零棱角突兀感）
                    for (int i = 0; i < segs; i++)
                    {
                        float a0 = Mathf.Lerp(0.10f, Mathf.PI - 0.10f, i / (float)segs);
                        float a1 = Mathf.Lerp(0.10f, Mathf.PI - 0.10f, (i + 1) / (float)segs);
                        Vector3 p0 = new Vector3(lr * archX, centerY + Mathf.Sin(a0) * archR, wz + Mathf.Cos(a0) * archR);
                        Vector3 p1 = new Vector3(lr * archX, centerY + Mathf.Sin(a1) * archR, wz + Mathf.Cos(a1) * archR);
                        mb.AddBeam(archSub, p0, p1, 0.082f, 0.058f);
                    }
                }
            }
        }

        private static void BuildExteriorHardware(SubmeshBuilder mb, VehicleKind kind)
        {
            bool isSuv = kind == VehicleKind.UrbanSUV;
            bool isVan = kind == VehicleKind.CityVan;
            bool isSport = kind == VehicleKind.PlayerSport;
            bool isEv = kind == VehicleKind.RideShareEV;
            bool isPolice = kind == VehicleKind.PoliceCruiser;

            float frontZ = isSuv ? 2.29f : (isSport ? 2.27f : (isVan ? 2.23f : 2.25f));
            float rearZ = isSuv || isVan ? -2.27f : -2.23f;
            float baseMirrorY = isSuv || isVan ? 1.12f : 0.98f;
            float mirrorZ = isVan ? 1.35f : (isSport ? 0.56f : 0.68f);
            float mirrorX = isSuv ? 1.03f : 0.99f;

            // 1) 左右空气动力学外后视镜（支架 + 车身同色镜壳）
            for (int lr = -1; lr <= 1; lr += 2)
            {
                mb.AddBeam(SubDarkTrim,
                    new Vector3(lr * (mirrorX - 0.12f), baseMirrorY - 0.03f, mirrorZ),
                    new Vector3(lr * mirrorX, baseMirrorY + 0.04f, mirrorZ - 0.04f), 0.05f, 0.045f);
                mb.AddBox(SubPrimary,
                    new Vector3(lr * (mirrorX + 0.06f), baseMirrorY + 0.05f, mirrorZ - 0.06f),
                    new Vector3(0.18f, 0.11f, 0.13f), Quaternion.Euler(0f, lr * -12f, 0f));
            }

            // 2) 前进气格栅、运动前唇与车标
            float grilleY = isSuv ? 0.72f : (isVan ? 0.66f : (isSport ? 0.46f : 0.60f));
            if (!isEv)
            {
                float grilleW = isSport ? 1.18f : 1.08f;
                float grilleH = isSuv ? 0.30f : (isSport ? 0.20f : 0.22f);
                mb.AddBox(SubDarkTrim, new Vector3(0f, grilleY, frontZ), new Vector3(grilleW, grilleH, 0.07f));
                // 镀铬横向格栅饰条
                int slats = isSuv ? 3 : 2;
                for (int k = 0; k < slats; k++)
                {
                    float sy = grilleY + Mathf.Lerp(-grilleH * 0.28f, grilleH * 0.28f, slats == 1 ? 0.5f : k / (float)(slats - 1));
                    mb.AddBox(SubChrome, new Vector3(0f, sy, frontZ + 0.035f), new Vector3(grilleW * 0.92f, 0.028f, 0.025f));
                }
            }
            else
            {
                // 新能源网约车封闭式低风阻前脸 + 下方熏黑进气口 + 贯穿饰条
                mb.AddBox(SubDarkTrim, new Vector3(0f, 0.40f, frontZ), new Vector3(1.26f, 0.16f, 0.07f));
                mb.AddBox(SubChrome, new Vector3(0f, 0.68f, frontZ + 0.01f), new Vector3(1.10f, 0.03f, 0.03f));
            }
            // 车头中网徽标
            mb.AddBox(SubChrome, new Vector3(0f, grilleY + (isEv ? 0.12f : 0.02f), frontZ + 0.045f), new Vector3(0.14f, 0.09f, 0.03f));

            // 前保险杠下唇 / 碳纤维前铲
            mb.AddBox(SubDarkTrim, new Vector3(0f, isSuv ? 0.35f : 0.25f, frontZ + 0.02f),
                new Vector3(isSport ? 1.76f : 1.62f, 0.08f, isSport ? 0.20f : 0.12f));

            // 3) 后扩散器 + 金属双出排气管（新能源车隐藏排气）
            mb.AddBox(SubDarkTrim, new Vector3(0f, isSuv ? 0.36f : 0.28f, rearZ - 0.02f),
                new Vector3(1.56f, 0.14f, 0.12f));
            if (!isEv)
            {
                int pipes = (isSport || isSuv || isPolice) ? 2 : 1;
                for (int p = 0; p < pipes; p++)
                {
                    float px = pipes == 1 ? 0.54f : (p == 0 ? -0.58f : 0.58f);
                    mb.AddCylinderZ(SubChrome, new Vector3(px, isSuv ? 0.36f : 0.28f, rearZ - 0.08f), 0.052f, 0.16f, 10);
                }
            }

            // 4) 前后标准中国号牌（津A蓝牌 / 津AD新能源绿牌 / 津·警白牌）
            mb.AddBox(SubPlate, new Vector3(0f, isSuv ? 0.50f : 0.42f, frontZ + 0.045f), new Vector3(0.46f, 0.14f, 0.025f));
            mb.AddBox(SubPlate, new Vector3(0f, isSuv ? 0.68f : 0.56f, rearZ - 0.03f), new Vector3(0.46f, 0.14f, 0.025f));

            // 5) 车型专属高辨识度套件
            if (isSport)
            {
                // 宽体侧裙扰流板
                for (int lr = -1; lr <= 1; lr += 2)
                    mb.AddBox(SubDarkTrim, new Vector3(lr * 0.96f, 0.24f, 0.05f), new Vector3(0.11f, 0.08f, 2.08f));

                // 机盖散热口
                mb.AddBox(SubDarkTrim, new Vector3(0f, 0.91f, 1.32f), new Vector3(0.56f, 0.035f, 0.38f), Quaternion.Euler(8f, 0f, 0f));

                // GT 碳纤维双支架大尾翼
                for (int lr = -1; lr <= 1; lr += 2)
                    mb.AddBeam(SubDarkTrim, new Vector3(lr * 0.52f, 0.92f, -1.96f), new Vector3(lr * 0.54f, 1.24f, -2.06f), 0.055f, 0.14f);
                mb.AddBox(SubDarkTrim, new Vector3(0f, 1.25f, -2.08f), new Vector3(1.80f, 0.055f, 0.28f), Quaternion.Euler(-7f, 0f, 0f));
                // 尾翼两端端板（主车漆点缀）
                for (int lr = -1; lr <= 1; lr += 2)
                    mb.AddBox(SubPrimary, new Vector3(lr * 0.91f, 1.24f, -2.08f), new Vector3(0.035f, 0.20f, 0.34f));
            }
            else if (isSuv)
            {
                // 车顶银色行李架纵轨 + 尾门扰流板
                for (int lr = -1; lr <= 1; lr += 2)
                {
                    mb.AddBox(SubChrome, new Vector3(lr * 0.64f, 1.79f, -0.62f), new Vector3(0.06f, 0.055f, 1.85f));
                    mb.AddBox(SubDarkTrim, new Vector3(lr * 0.64f, 1.74f, -1.35f), new Vector3(0.06f, 0.08f, 0.12f));
                    mb.AddBox(SubDarkTrim, new Vector3(lr * 0.64f, 1.74f,  0.12f), new Vector3(0.06f, 0.08f, 0.12f));
                }
                mb.AddBox(SubPrimary, new Vector3(0f, 1.70f, -1.86f), new Vector3(1.44f, 0.08f, 0.22f), Quaternion.Euler(10f, 0f, 0f));
            }
            else if (isPolice)
            {
                // 公安特警重型钢制前防撞推杆 (Push Bumper / Bullbar)
                for (int lr = -1; lr <= 1; lr += 2)
                    mb.AddBox(SubDarkTrim, new Vector3(lr * 0.42f, 0.60f, frontZ + 0.10f), new Vector3(0.08f, 0.50f, 0.12f));
                mb.AddBox(SubDarkTrim, new Vector3(0f, 0.78f, frontZ + 0.11f), new Vector3(1.06f, 0.065f, 0.075f));
                mb.AddBox(SubDarkTrim, new Vector3(0f, 0.48f, frontZ + 0.11f), new Vector3(1.18f, 0.075f, 0.085f));

                // 车尾双通信鞭状天线
                for (int lr = -1; lr <= 1; lr += 2)
                    mb.AddBeam(SubDarkTrim, new Vector3(lr * 0.62f, 0.98f, -1.96f), new Vector3(lr * 0.66f, 1.82f, -2.08f), 0.022f, 0.022f);

                // 车顶警灯金属底座导轨
                mb.AddBox(SubDarkTrim, new Vector3(0f, 1.53f, -0.22f), new Vector3(1.26f, 0.05f, 0.30f));
            }
            else if (isEv)
            {
                // 现代新能源溜背小鸭尾
                mb.AddBox(SubDarkTrim, new Vector3(0f, 1.00f, -2.14f), new Vector3(1.58f, 0.05f, 0.14f), Quaternion.Euler(-15f, 0f, 0f));
            }
        }

        // ── 精细 3D 轮胎 + 5 辐金属合金轮毂 + 刹车卡钳 ───────────

        private static Mesh BuildWheelMeshInternal(bool rightSide, bool sportRim)
        {
            var mb = new SubmeshBuilder(3);
            const int segs = 20;
            const float outerR = 0.36f;
            const float shoulderR = 0.34f;
            const float rimR = 0.235f;
            const float halfW = 0.125f;
            const float treadHalfW = 0.102f;
            float outSign = rightSide ? 1f : -1f;

            // 1) 20 边倒角橡胶胎面与胎肩胎壁
            for (int i = 0; i < segs; i++)
            {
                float a0 = i / (float)segs * Mathf.PI * 2f;
                float a1 = (i + 1) / (float)segs * Mathf.PI * 2f;
                float c0 = Mathf.Cos(a0), s0 = Mathf.Sin(a0);
                float c1 = Mathf.Cos(a1), s1 = Mathf.Sin(a1);
                Vector3 radOut = new Vector3(0f, (s0 + s1) * 0.5f, (c0 + c1) * 0.5f);

                // 胎面主环
                Vector3 tl0 = new Vector3(-treadHalfW, s0 * outerR, c0 * outerR);
                Vector3 tl1 = new Vector3(-treadHalfW, s1 * outerR, c1 * outerR);
                Vector3 tr0 = new Vector3( treadHalfW, s0 * outerR, c0 * outerR);
                Vector3 tr1 = new Vector3( treadHalfW, s1 * outerR, c1 * outerR);
                mb.AddQuadOutward(WheelSubTire, tl0, tl1, tr1, tr0, radOut);

                // 左右胎肩倒角 + 胎壁到轮辋外缘
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 t0 = new Vector3(side * treadHalfW, s0 * outerR, c0 * outerR);
                    Vector3 t1 = new Vector3(side * treadHalfW, s1 * outerR, c1 * outerR);
                    Vector3 sh0 = new Vector3(side * halfW, s0 * shoulderR, c0 * shoulderR);
                    Vector3 sh1 = new Vector3(side * halfW, s1 * shoulderR, c1 * shoulderR);
                    Vector3 rm0 = new Vector3(side * (halfW - 0.01f), s0 * rimR, c0 * rimR);
                    Vector3 rm1 = new Vector3(side * (halfW - 0.01f), s1 * rimR, c1 * rimR);

                    mb.AddQuadOutward(WheelSubTire, t0, t1, sh1, sh0, radOut + Vector3.right * (side * 0.6f));
                    mb.AddQuadOutward(WheelSubTire, sh0, sh1, rm1, rm0, Vector3.right * side);

                    // 金属外圈轮辋亮边（深凹盘面）
                    Vector3 lip0 = new Vector3(side * (halfW - 0.01f), s0 * (rimR - 0.025f), c0 * (rimR - 0.025f));
                    Vector3 lip1 = new Vector3(side * (halfW - 0.01f), s1 * (rimR - 0.025f), c1 * (rimR - 0.025f));
                    Vector3 in0 = new Vector3(side * (halfW - 0.055f), s0 * (rimR - 0.032f), c0 * (rimR - 0.032f));
                    Vector3 in1 = new Vector3(side * (halfW - 0.055f), s1 * (rimR - 0.032f), c1 * (rimR - 0.032f));

                    mb.AddQuadOutward(WheelSubRim, rm0, rm1, lip1, lip0, Vector3.right * side);
                    mb.AddQuadOutward(WheelSubRim, lip0, lip1, in1, in0, -radOut);
                }
            }

            // 2) 轮毂内腔背板（刹车盘暗底）
            mb.AddCylinderX(WheelSubTire, Vector3.zero, rimR - 0.032f, (halfW - 0.055f) * 2f, 12);

            // 3) 外侧 5 辐立体金属合金轮辐 + 中心轴盖 + 运动卡钳点缀
            float faceX = outSign * (halfW - 0.026f);
            mb.AddCylinderX(WheelSubRim, new Vector3(faceX - outSign * 0.01f, 0f, 0f), 0.068f, 0.045f, 12);
            mb.AddCylinderX(WheelSubCaliper, new Vector3(faceX + outSign * 0.012f, 0f, 0f), 0.034f, 0.015f, 10);

            int spokeCount = sportRim ? 5 : 6;
            float spokeThick = sportRim ? 0.036f : 0.044f;
            for (int k = 0; k < spokeCount; k++)
            {
                float ang = k / (float)spokeCount * Mathf.PI * 2f;
                Vector3 inner = new Vector3(faceX, Mathf.Sin(ang) * 0.05f, Mathf.Cos(ang) * 0.05f);
                Vector3 outer = new Vector3(faceX - outSign * 0.012f, Mathf.Sin(ang) * (rimR - 0.02f), Mathf.Cos(ang) * (rimR - 0.02f));
                mb.AddBeam(WheelSubRim, inner, outer, 0.024f, spokeThick);
            }

            // 刹车卡钳（位于轮毂内侧靠前上方，运动街跑与警车显露醒目红/银卡钳）
            mb.AddBox(WheelSubCaliper, new Vector3(outSign * (halfW - 0.048f), 0.06f, 0.11f), new Vector3(0.035f, 0.11f, 0.065f));

            return mb.Build($"DetailedWheel_{(rightSide ? "R" : "L")}_{(sportRim ? "Sport" : "Std")}");
        }
    }
}

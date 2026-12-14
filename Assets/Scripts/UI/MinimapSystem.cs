using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TianjinGTA
{
    /// <summary>
    /// 左下角 GTA 风格旋转战术雷达与 3D 导航小地图：
    /// - 绑定 Resources/HaiheMinimap.png 1024×1024 真实海河九桥底图，支持 M 键两档视距切换 (330m / 900m)
    /// - 随玩家车头/镜头朝向实时旋转，指北针 N 同步环绕
    /// - 实时绘制金色 3D A* GPS 导航折线、警车红蓝闪烁光标 + 高架/地道 ▲▼ 指示、封桥红色 ✕ 警示、安全屋与任务图标
    /// </summary>
    public class MinimapSystem : MonoBehaviour
    {
        public static MinimapSystem Instance { get; private set; }

        public RoadGraph Graph;
        public PlayerController Player;
        public WantedSystem Wanted;

        public float NearViewRadius = 330f;
        public float FarViewRadius = 900f;
        public bool IsZoomedOut { get; private set; }
        public Texture2D MapTexture { get; private set; }

        private RectTransform _frameRect;
        private RectTransform _viewportRect;
        private RectTransform _mapPivot;
        private RectTransform _rawMapRect;
        private RectTransform _compassNRect;
        private Text _zoomBadgeText;

        private readonly List<RectTransform> _gpsSegments = new List<RectTransform>(72);
        private readonly List<RectTransform> _policeDots = new List<RectTransform>(10);
        private readonly List<Image> _policeImages = new List<Image>(10);
        private readonly List<Text> _policeElevTexts = new List<Text>(10);
        private readonly List<RectTransform> _safehouseIcons = new List<RectTransform>(4);
        private readonly List<RectTransform> _missionStartIcons = new List<RectTransform>(4);

        private RectTransform _activeGoalIcon;
        private RectTransform _blockedBridgeIcon;

        private const float ViewportPixels = 248f;
        private float _currentRadius = 330f;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void BuildUI(Transform canvasTransform, Font font)
        {
            if (_frameRect != null) return;

            MapTexture = Resources.Load<Texture2D>("HaiheMinimap");

            // 外框底座
            var frameGo = new GameObject("MinimapFrame");
            frameGo.transform.SetParent(canvasTransform, false);
            _frameRect = frameGo.AddComponent<RectTransform>();
            _frameRect.anchorMin = new Vector2(0f, 0f);
            _frameRect.anchorMax = new Vector2(0f, 0f);
            _frameRect.pivot = new Vector2(0f, 0f);
            _frameRect.anchoredPosition = new Vector2(26f, 26f);
            _frameRect.sizeDelta = new Vector2(264f, 264f);

            var frameImg = frameGo.AddComponent<Image>();
            frameImg.color = new Color(0.05f, 0.07f, 0.10f, 0.94f);

            var outline = frameGo.AddComponent<Outline>();
            outline.effectColor = new Color(0.24f, 0.62f, 0.88f, 0.72f);
            outline.effectDistance = new Vector2(2f, 2f);

            // 裁切视口 (RectMask2D)
            var vpGo = new GameObject("Viewport");
            vpGo.transform.SetParent(_frameRect, false);
            _viewportRect = vpGo.AddComponent<RectTransform>();
            _viewportRect.anchorMin = new Vector2(0.5f, 0.5f);
            _viewportRect.anchorMax = new Vector2(0.5f, 0.5f);
            _viewportRect.pivot = new Vector2(0.5f, 0.5f);
            _viewportRect.anchoredPosition = Vector2.zero;
            _viewportRect.sizeDelta = new Vector2(ViewportPixels, ViewportPixels);

            var vpBg = vpGo.AddComponent<Image>();
            vpBg.color = new Color(0.06f, 0.08f, 0.12f, 1f);
            vpGo.AddComponent<RectMask2D>();

            // 地图旋转枢轴（围绕中心玩家旋转）
            var pivotGo = new GameObject("MapPivot");
            pivotGo.transform.SetParent(_viewportRect, false);
            _mapPivot = pivotGo.AddComponent<RectTransform>();
            _mapPivot.anchorMin = new Vector2(0.5f, 0.5f);
            _mapPivot.anchorMax = new Vector2(0.5f, 0.5f);
            _mapPivot.pivot = new Vector2(0.5f, 0.5f);
            _mapPivot.anchoredPosition = Vector2.zero;
            _mapPivot.sizeDelta = Vector2.zero;

            // 海河九桥真实 OSM 底图
            var mapGo = new GameObject("HaiheOsmBaseMap");
            mapGo.transform.SetParent(_mapPivot, false);
            _rawMapRect = mapGo.AddComponent<RectTransform>();
            _rawMapRect.anchorMin = new Vector2(0.5f, 0.5f);
            _rawMapRect.anchorMax = new Vector2(0.5f, 0.5f);
            _rawMapRect.pivot = new Vector2(0.5f, 0.5f);
            var rawImg = mapGo.AddComponent<RawImage>();
            rawImg.texture = MapTexture;
            rawImg.color = MapTexture != null ? Color.white : new Color(0.10f, 0.13f, 0.18f, 1f);

            // 预分配 GPS 折线段池 (72 段)
            var gpsRoot = new GameObject("GpsRoutePool").transform;
            gpsRoot.SetParent(_mapPivot, false);
            for (int i = 0; i < 72; i++)
            {
                var segGo = new GameObject("GpsSeg_" + i);
                segGo.transform.SetParent(gpsRoot, false);
                var rt = segGo.AddComponent<RectTransform>();
                rt.pivot = new Vector2(0f, 0.5f);
                var img = segGo.AddComponent<Image>();
                img.color = new Color(1.0f, 0.80f, 0.18f, 0.94f);
                segGo.SetActive(false);
                _gpsSegments.Add(rt);
            }

            // 安全屋与任务起点图标池
            for (int i = 0; i < 4; i++)
            {
                _safehouseIcons.Add(CreateBadgeIcon(_mapPivot, font, "H", new Color(0.14f, 0.86f, 0.48f), 20f));
                _missionStartIcons.Add(CreateBadgeIcon(_mapPivot, font, "★", new Color(1.0f, 0.78f, 0.16f), 22f));
            }

            _blockedBridgeIcon = CreateBadgeIcon(_mapPivot, font, "✕", new Color(0.95f, 0.18f, 0.20f), 24f);
            _activeGoalIcon = CreateBadgeIcon(_mapPivot, font, "◎", new Color(1.0f, 0.84f, 0.18f), 24f);

            // 警车红蓝闪烁光标池 (10 个)
            for (int i = 0; i < 10; i++)
            {
                var pGo = new GameObject("PoliceBlip_" + i);
                pGo.transform.SetParent(_mapPivot, false);
                var prt = pGo.AddComponent<RectTransform>();
                prt.sizeDelta = new Vector2(12f, 12f);
                var pImg = pGo.AddComponent<Image>();
                pImg.color = new Color(1f, 0.2f, 0.25f, 0.95f);

                var elevGo = new GameObject("Elev");
                elevGo.transform.SetParent(prt, false);
                var ert = elevGo.AddComponent<RectTransform>();
                ert.anchoredPosition = new Vector2(0f, 11f);
                ert.sizeDelta = new Vector2(22f, 16f);
                var etxt = elevGo.AddComponent<Text>();
                etxt.font = font;
                etxt.fontSize = 11;
                etxt.alignment = TextAnchor.MiddleCenter;
                etxt.color = Color.white;

                pGo.SetActive(false);
                _policeDots.Add(prt);
                _policeImages.Add(pImg);
                _policeElevTexts.Add(etxt);
            }

            // 中心玩家三角箭头（始终朝正上方 = 当前前进方向）
            var playerBlip = CreateBadgeIcon(_viewportRect, font, "▲", new Color(0.25f, 0.92f, 1.0f), 22f);
            playerBlip.GetComponent<Image>().color = new Color(0.06f, 0.14f, 0.22f, 0.85f);
            playerBlip.anchoredPosition = Vector2.zero;
            playerBlip.gameObject.SetActive(true);

            // 指北针 N 徽标
            _compassNRect = CreateBadgeIcon(_frameRect, font, "N", new Color(0.92f, 0.26f, 0.26f), 20f);
            _compassNRect.gameObject.SetActive(true);

            // 右上角缩放档位角标
            var zGo = new GameObject("ZoomTag");
            zGo.transform.SetParent(_frameRect, false);
            var zRt = zGo.AddComponent<RectTransform>();
            zRt.anchorMin = new Vector2(1f, 1f);
            zRt.anchorMax = new Vector2(1f, 1f);
            zRt.pivot = new Vector2(1f, 1f);
            zRt.anchoredPosition = new Vector2(-8f, -6f);
            zRt.sizeDelta = new Vector2(96f, 20f);
            _zoomBadgeText = zGo.AddComponent<Text>();
            _zoomBadgeText.font = font;
            _zoomBadgeText.fontSize = 11;
            _zoomBadgeText.alignment = TextAnchor.MiddleRight;
            _zoomBadgeText.color = new Color(0.75f, 0.84f, 0.94f, 0.85f);
            _zoomBadgeText.text = "[M] 街区雷达";
        }

        private static RectTransform CreateBadgeIcon(Transform parent, Font font, string glyph, Color bgCol, float size)
        {
            var go = new GameObject("Icon_" + glyph);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(size, size);
            var img = go.AddComponent<Image>();
            img.color = bgCol;

            var tGo = new GameObject("Glyph");
            tGo.transform.SetParent(rt, false);
            var trt = tGo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;
            var txt = tGo.AddComponent<Text>();
            txt.font = font;
            txt.text = glyph;
            txt.fontSize = Mathf.RoundToInt(size * 0.62f);
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = new Color(0.06f, 0.08f, 0.10f, 1f);

            go.SetActive(false);
            return rt;
        }

        private void LateUpdate()
        {
            if (_frameRect == null) return;
            if (Graph == null) Graph = GameBootstrap.Graph;
            if (Player == null) Player = PlayerController.Instance;
            if (Wanted == null) Wanted = WantedSystem.Instance;
            if (Player == null) return;

            if (Input.GetKeyDown(KeyCode.M))
            {
                IsZoomedOut = !IsZoomedOut;
                if (_zoomBadgeText != null)
                    _zoomBadgeText.text = IsZoomedOut ? "[M] 全城鸟瞰" : "[M] 街区雷达";
            }

            float targetRadius = IsZoomedOut ? FarViewRadius : NearViewRadius;
            _currentRadius = Mathf.Lerp(_currentRadius, targetRadius, Time.deltaTime * 9f);

            Transform refTf = Player.Vehicle != null ? Player.Vehicle.transform : Player.transform;
            Vector3 pPos = refTf.position;
            float headingYaw = refTf.eulerAngles.y;
            if (Player.Vehicle == null && Player.Cam != null)
                headingYaw = Player.Cam.transform.eulerAngles.y;

            float ppm = ViewportPixels / (2f * Mathf.Max(50f, _currentRadius));
            const float worldSpan = 3750f;

            _mapPivot.localRotation = Quaternion.Euler(0f, 0f, headingYaw);

            if (_rawMapRect != null)
            {
                _rawMapRect.sizeDelta = new Vector2(worldSpan * ppm, worldSpan * ppm);
                _rawMapRect.anchoredPosition = new Vector2(-pPos.x * ppm, -pPos.z * ppm);
            }

            // 指北针绕边框旋转：北方向 (0, 1) 在 +headingYaw 旋转下位于 (-sin, cos)
            if (_compassNRect != null)
            {
                float rad = headingYaw * Mathf.Deg2Rad;
                _compassNRect.anchoredPosition = new Vector2(-Mathf.Sin(rad), Mathf.Cos(rad)) * 118f;
            }

            UpdateGpsSegments(pPos, ppm);
            UpdatePoiIcons(pPos, ppm);
            UpdatePoliceBlips(pPos, ppm);
        }

        private void UpdateGpsSegments(Vector3 pPos, float ppm)
        {
            var mm = MissionManager.Instance;
            var pts = (mm != null && mm.IsMissionActive) ? mm.CurrentGpsPath : null;
            int used = 0;

            if (pts != null && pts.Count >= 2)
            {
                float maxDrawDistSq = (_currentRadius * 1.55f) * (_currentRadius * 1.55f);
                for (int i = 0; i < pts.Count - 1 && used < _gpsSegments.Count; i++)
                {
                    Vector3 a3 = pts[i];
                    Vector3 b3 = pts[i + 1];
                    if ((a3 - pPos).sqrMagnitude > maxDrawDistSq && (b3 - pPos).sqrMagnitude > maxDrawDistSq)
                        continue;

                    Vector2 a = new Vector2((a3.x - pPos.x) * ppm, (a3.z - pPos.z) * ppm);
                    Vector2 b = new Vector2((b3.x - pPos.x) * ppm, (b3.z - pPos.z) * ppm);
                    Vector2 d = b - a;
                    float len = d.magnitude;
                    if (len < 1.2f) continue;

                    var seg = _gpsSegments[used++];
                    seg.gameObject.SetActive(true);
                    seg.anchoredPosition = a;
                    seg.sizeDelta = new Vector2(len + 1.2f, 4.5f);
                    float ang = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
                    seg.localRotation = Quaternion.Euler(0f, 0f, ang);
                }
            }

            for (int i = used; i < _gpsSegments.Count; i++)
                if (_gpsSegments[i].gameObject.activeSelf)
                    _gpsSegments[i].gameObject.SetActive(false);
        }

        private void UpdatePoiIcons(Vector3 pPos, float ppm)
        {
            float clampLim = ViewportPixels * 0.46f;

            // 1) 安全屋
            var gsm = GameSessionManager.Instance;
            int shCount = gsm != null ? gsm.Safehouses.Count : 0;
            for (int i = 0; i < _safehouseIcons.Count; i++)
            {
                var icon = _safehouseIcons[i];
                if (i < shCount)
                {
                    Vector3 sp = gsm.Safehouses[i].Position;
                    Vector2 ui = new Vector2((sp.x - pPos.x) * ppm, (sp.z - pPos.z) * ppm);
                    bool visible = Mathf.Abs(ui.x) < clampLim * 1.15f && Mathf.Abs(ui.y) < clampLim * 1.15f;
                    icon.gameObject.SetActive(visible);
                    if (visible)
                    {
                        icon.anchoredPosition = ui;
                        icon.rotation = Quaternion.identity;
                    }
                }
                else icon.gameObject.SetActive(false);
            }

            // 2) 任务起点 / 当前任务终点（终点超出视距时吸附在雷达边缘指引跨河方向）
            var mm = MissionManager.Instance;
            if (mm != null && mm.IsMissionActive)
            {
                for (int i = 0; i < _missionStartIcons.Count; i++)
                    _missionStartIcons[i].gameObject.SetActive(false);

                Vector3 gp = mm.CurrentObjectivePos;
                Vector2 ui = new Vector2((gp.x - pPos.x) * ppm, (gp.z - pPos.z) * ppm);
                // 将枢轴空间点旋回视口空间做方形边界钳制，再反旋回枢轴空间
                Vector2 vpSpace = (Vector2)(_mapPivot.localRotation * ui);
                float maxAbs = Mathf.Max(Mathf.Abs(vpSpace.x), Mathf.Abs(vpSpace.y));
                if (maxAbs > clampLim)
                {
                    vpSpace *= clampLim / maxAbs;
                    ui = (Vector2)(Quaternion.Inverse(_mapPivot.localRotation) * vpSpace);
                }
                _activeGoalIcon.gameObject.SetActive(true);
                _activeGoalIcon.anchoredPosition = ui;
                _activeGoalIcon.rotation = Quaternion.identity;
            }
            else
            {
                _activeGoalIcon.gameObject.SetActive(false);
                int mCount = mm != null ? mm.Missions.Count : 0;
                for (int i = 0; i < _missionStartIcons.Count; i++)
                {
                    var icon = _missionStartIcons[i];
                    if (i < mCount)
                    {
                        Vector3 mp = mm.Missions[i].SnappedStart;
                        Vector2 ui = new Vector2((mp.x - pPos.x) * ppm, (mp.z - pPos.z) * ppm);
                        Vector2 vpSpace = (Vector2)(_mapPivot.localRotation * ui);
                        float maxAbs = Mathf.Max(Mathf.Abs(vpSpace.x), Mathf.Abs(vpSpace.y));
                        if (maxAbs > clampLim)
                        {
                            vpSpace *= clampLim / maxAbs;
                            ui = (Vector2)(Quaternion.Inverse(_mapPivot.localRotation) * vpSpace);
                        }
                        icon.gameObject.SetActive(true);
                        icon.anchoredPosition = ui;
                        icon.rotation = Quaternion.identity;
                    }
                    else icon.gameObject.SetActive(false);
                }
            }

            // 3) 封锁大桥红色闪烁 ✕ 标记
            if (Wanted != null && Wanted.BlockedBridgeIndex >= 0 && Graph != null && Wanted.BlockedBridgeIndex < Graph.Bridges.Count)
            {
                Vector3 bp = Graph.Bridges[Wanted.BlockedBridgeIndex].Center3D;
                Vector2 ui = new Vector2((bp.x - pPos.x) * ppm, (bp.z - pPos.z) * ppm);
                _blockedBridgeIcon.gameObject.SetActive(true);
                _blockedBridgeIcon.anchoredPosition = ui;
                _blockedBridgeIcon.rotation = Quaternion.identity;
                float pulse = 0.88f + 0.18f * Mathf.Sin(Time.time * 8f);
                _blockedBridgeIcon.localScale = new Vector3(pulse, pulse, 1f);
            }
            else
            {
                _blockedBridgeIcon.gameObject.SetActive(false);
            }
        }

        private void UpdatePoliceBlips(Vector3 pPos, float ppm)
        {
            var police = PoliceCarAI.Active;
            bool redPhase = Mathf.FloorToInt(Time.time * 7f) % 2 == 0;
            Color strobeCol = redPhase ? new Color(1f, 0.20f, 0.22f, 0.96f) : new Color(0.20f, 0.55f, 1f, 0.96f);

            int used = 0;
            for (int i = 0; i < police.Count && used < _policeDots.Count; i++)
            {
                if (police[i] == null) continue;
                Vector3 up = police[i].transform.position;
                Vector2 ui = new Vector2((up.x - pPos.x) * ppm, (up.z - pPos.z) * ppm);
                if (ui.sqrMagnitude > (ViewportPixels * 0.72f) * (ViewportPixels * 0.72f)) continue;

                var dot = _policeDots[used];
                dot.gameObject.SetActive(true);
                dot.anchoredPosition = ui;
                dot.rotation = Quaternion.identity;
                _policeImages[used].color = strobeCol;

                float dy = up.y - pPos.y;
                _policeElevTexts[used].text = dy > 3.6f ? "▲" : (dy < -3.6f ? "▼" : "");
                used++;
            }

            for (int i = used; i < _policeDots.Count; i++)
                if (_policeDots[i].gameObject.activeSelf)
                    _policeDots[i].gameObject.SetActive(false);
        }
    }
}

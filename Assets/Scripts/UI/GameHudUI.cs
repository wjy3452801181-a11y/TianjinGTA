using UnityEngine;
using UnityEngine.UI;

namespace TianjinGTA
{
    /// <summary>
    /// 现代化 GTA 风格全屏 uGUI HUD 界面：
    /// - 右上角：3 星红蓝爆闪通缉栏 + 封锁大桥告警 + 玩家现金 (¥) + 昼夜时段 + 跨河任务倒计时面板
    /// - 右下角：大号数字车速表 (KM/H) + 当前驾驶天津车型徽章 + 车辆耐久血条 + 真实天津路牌与三维高架/地道高度角标
    /// - 屏幕中上：任务开始/完成、被捕归案 (BUSTED)、座驾报废 (WRECKED) 动态横幅与被捕进度条
    /// - 底部提示条：精简快捷键指引（按 H 可折叠）
    /// </summary>
    public class GameHudUI : MonoBehaviour
    {
        public static GameHudUI Instance { get; private set; }

        public RoadGraph Graph;
        public PlayerController Player;
        public WantedSystem Wanted;

        public Canvas HudCanvas { get; private set; }
        public Font UiFont { get; private set; }

        private Text _starsText;
        private Text _blockadeTagText;
        private Text _cashText;
        private Text _timePhaseText;

        private RectTransform _missionCardRect;
        private Text _missionTitleText;
        private Text _missionGoalText;
        private Text _missionTimerText;

        private Text _speedValueText;
        private Text _vehicleNameText;
        private Image _hpFillImage;
        private Text _streetBadgeText;

        private GameObject _bannerPanel;
        private Image _bannerAccentBar;
        private Text _bannerTitleText;
        private Text _bannerSubText;
        private float _bannerTimer;

        private GameObject _bustedMeterPanel;
        private Image _bustedFillImage;

        private GameObject _controlsHintBar;
        private float _streetLookupTimer;
        private string _cachedStreetDisplay = "天津市区 · 地面";

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            UiFont = ResolveChineseFont();
            BuildCanvasHierarchy();
        }

        private void Start()
        {
            if (Graph == null) Graph = GameBootstrap.Graph;
            if (Player == null) Player = PlayerController.Instance;
            if (Wanted == null) Wanted = WantedSystem.Instance;

            var minimap = GetComponent<MinimapSystem>();
            if (minimap == null) minimap = gameObject.AddComponent<MinimapSystem>();
            minimap.Graph = Graph;
            minimap.Player = Player;
            minimap.Wanted = Wanted;
            minimap.BuildUI(HudCanvas.transform, UiFont);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public static Font ResolveChineseFont()
        {
            Font f = null;
            try
            {
                f = Font.CreateDynamicFontFromOSFont(
                    new[] { "PingFang SC", "Heiti SC", "STHeiti", "Microsoft YaHei", "Arial Unicode MS", "Arial" }, 18);
            }
            catch
            {
                // Ignore OS font fallback exception
            }
            if (f == null)
                f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            return f;
        }

        private void BuildCanvasHierarchy()
        {
            var canvasGo = new GameObject("TianjinGTA_HUDCanvas");
            canvasGo.transform.SetParent(transform, false);
            HudCanvas = canvasGo.AddComponent<Canvas>();
            HudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            HudCanvas.sortingOrder = 20;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            BuildTopRightCluster(canvasGo.transform);
            BuildBottomRightCluster(canvasGo.transform);
            BuildCenterEventBanner(canvasGo.transform);
            BuildBottomControlsStrip(canvasGo.transform);
        }

        private void BuildTopRightCluster(Transform root)
        {
            var panel = CreatePanel(root, "TopRightStatus",
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-28f, -24f), new Vector2(390f, 134f),
                new Color(0.05f, 0.07f, 0.11f, 0.86f));

            _starsText = CreateText(panel, "Stars", new Vector2(1f, 1f), new Vector2(-18f, -12f),
                new Vector2(354f, 40f), 31, FontStyle.Bold, TextAnchor.MiddleRight, new Color(1f, 0.82f, 0.22f));

            _cashText = CreateText(panel, "Cash", new Vector2(1f, 1f), new Vector2(-18f, -54f),
                new Vector2(210f, 34f), 25, FontStyle.Bold, TextAnchor.MiddleRight, new Color(0.24f, 0.94f, 0.54f));

            _timePhaseText = CreateText(panel, "TimePhase", new Vector2(0f, 1f), new Vector2(16f, -56f),
                new Vector2(165f, 30f), 15, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.76f, 0.84f, 0.95f));
            _timePhaseText.rectTransform.pivot = new Vector2(0f, 1f);

            _blockadeTagText = CreateText(panel, "BlockadeTag", new Vector2(1f, 1f), new Vector2(-18f, -94f),
                new Vector2(354f, 28f), 15, FontStyle.Bold, TextAnchor.MiddleRight, new Color(1f, 0.36f, 0.36f));

            // 任务追踪卡片
            _missionCardRect = CreatePanel(root, "MissionCard",
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-28f, -170f), new Vector2(390f, 102f),
                new Color(0.06f, 0.08f, 0.13f, 0.86f));

            var accent = CreatePanel(_missionCardRect, "GoldBar",
                new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f),
                Vector2.zero, new Vector2(5f, 0f), new Color(1f, 0.78f, 0.16f, 1f));
            accent.offsetMin = new Vector2(0f, 0f);
            accent.offsetMax = new Vector2(5f, 0f);

            _missionTitleText = CreateText(_missionCardRect, "MissionTitle", new Vector2(0f, 1f), new Vector2(16f, -10f),
                new Vector2(265f, 28f), 18, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.84f, 0.25f));
            _missionTitleText.rectTransform.pivot = new Vector2(0f, 1f);

            _missionTimerText = CreateText(_missionCardRect, "MissionTimer", new Vector2(1f, 1f), new Vector2(-14f, -10f),
                new Vector2(96f, 28f), 20, FontStyle.Bold, TextAnchor.MiddleRight, Color.white);

            _missionGoalText = CreateText(_missionCardRect, "MissionGoal", new Vector2(0f, 1f), new Vector2(16f, -42f),
                new Vector2(358f, 50f), 14, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.84f, 0.89f, 0.95f));
            _missionGoalText.rectTransform.pivot = new Vector2(0f, 1f);
            _missionGoalText.horizontalOverflow = HorizontalWrapMode.Wrap;
        }

        private void BuildBottomRightCluster(Transform root)
        {
            var panel = CreatePanel(root, "BottomRightTelemetry",
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-28f, 56f), new Vector2(356f, 148f),
                new Color(0.05f, 0.07f, 0.11f, 0.88f));

            _speedValueText = CreateText(panel, "SpeedVal", new Vector2(1f, 1f), new Vector2(-84f, -10f),
                new Vector2(150f, 64f), 50, FontStyle.Bold, TextAnchor.LowerRight, Color.white);

            var unitTxt = CreateText(panel, "SpeedUnit", new Vector2(1f, 1f), new Vector2(-18f, -26f),
                new Vector2(62f, 42f), 16, FontStyle.Bold, TextAnchor.LowerLeft, new Color(0.55f, 0.78f, 0.98f));
            unitTxt.text = "KM/H";

            _vehicleNameText = CreateText(panel, "VehicleName", new Vector2(0f, 1f), new Vector2(18f, -18f),
                new Vector2(165f, 30f), 17, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.45f, 0.88f, 1f));
            _vehicleNameText.rectTransform.pivot = new Vector2(0f, 1f);

            // 车辆耐久条背景与前景
            var hpBg = CreatePanel(panel, "HpBarBg",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(18f, -82f), new Vector2(320f, 12f), new Color(0.16f, 0.19f, 0.24f, 0.95f));

            var hpFillGo = new GameObject("HpFill");
            hpFillGo.transform.SetParent(hpBg, false);
            var hpFillRt = hpFillGo.AddComponent<RectTransform>();
            hpFillRt.anchorMin = new Vector2(0f, 0f);
            hpFillRt.anchorMax = new Vector2(1f, 1f);
            hpFillRt.pivot = new Vector2(0f, 0.5f);
            hpFillRt.offsetMin = Vector2.zero;
            hpFillRt.offsetMax = Vector2.zero;
            _hpFillImage = hpFillGo.AddComponent<Image>();
            _hpFillImage.color = new Color(0.22f, 0.92f, 0.54f, 1f);

            // 天津真实路牌与三维高架/地道层高指示
            _streetBadgeText = CreateText(panel, "StreetName", new Vector2(1f, 0f), new Vector2(-18f, 12f),
                new Vector2(320f, 30f), 16, FontStyle.Bold, TextAnchor.MiddleRight, new Color(0.95f, 0.96f, 0.98f));
            _streetBadgeText.rectTransform.anchorMin = new Vector2(1f, 0f);
            _streetBadgeText.rectTransform.anchorMax = new Vector2(1f, 0f);
            _streetBadgeText.rectTransform.pivot = new Vector2(1f, 0f);
        }

        private void BuildCenterEventBanner(Transform root)
        {
            var bannerRt = CreatePanel(root, "CenterBanner",
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -44f), new Vector2(640f, 92f),
                new Color(0.04f, 0.06f, 0.10f, 0.92f));
            _bannerPanel = bannerRt.gameObject;

            var topBar = CreatePanel(bannerRt, "AccentTop",
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                Vector2.zero, new Vector2(0f, 5f), new Color(1f, 0.80f, 0.20f, 1f));
            topBar.offsetMin = new Vector2(0f, -5f);
            topBar.offsetMax = new Vector2(0f, 0f);
            _bannerAccentBar = topBar.GetComponent<Image>();

            _bannerTitleText = CreateText(bannerRt, "BannerTitle", new Vector2(0.5f, 1f), new Vector2(0f, -12f),
                new Vector2(600f, 36f), 25, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            _bannerTitleText.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            _bannerTitleText.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            _bannerTitleText.rectTransform.pivot = new Vector2(0.5f, 1f);

            _bannerSubText = CreateText(bannerRt, "BannerSub", new Vector2(0.5f, 1f), new Vector2(0f, -50f),
                new Vector2(600f, 30f), 16, FontStyle.Normal, TextAnchor.MiddleCenter, new Color(0.84f, 0.90f, 0.96f));
            _bannerSubText.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            _bannerSubText.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            _bannerSubText.rectTransform.pivot = new Vector2(0.5f, 1f);

            _bannerPanel.SetActive(false);

            // 警方近身围捕读条
            var bustedRt = CreatePanel(root, "BustedProgressPanel",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 185f), new Vector2(360f, 44f),
                new Color(0.14f, 0.03f, 0.05f, 0.90f));
            _bustedMeterPanel = bustedRt.gameObject;

            var bLbl = CreateText(bustedRt, "BustedLbl", new Vector2(0.5f, 1f), new Vector2(0f, -4f),
                new Vector2(340f, 22f), 14, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(1f, 0.38f, 0.40f));
            bLbl.rectTransform.anchorMin = new Vector2(0.5f, 1f);
            bLbl.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            bLbl.rectTransform.pivot = new Vector2(0.5f, 1f);
            bLbl.text = "警方近身围捕中 · 立刻加速冲出包围！";

            var barBg = CreatePanel(bustedRt, "BarBg",
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 7f), new Vector2(328f, 10f), new Color(0.25f, 0.08f, 0.10f, 1f));
            var fillGo = new GameObject("Fill");
            fillGo.transform.SetParent(barBg, false);
            var frt = fillGo.AddComponent<RectTransform>();
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = Vector2.one;
            frt.pivot = new Vector2(0f, 0.5f);
            frt.offsetMin = Vector2.zero;
            frt.offsetMax = Vector2.zero;
            _bustedFillImage = fillGo.AddComponent<Image>();
            _bustedFillImage.color = new Color(1f, 0.20f, 0.24f, 1f);

            _bustedMeterPanel.SetActive(false);
        }

        private void BuildBottomControlsStrip(Transform root)
        {
            var bar = CreatePanel(root, "ControlsStrip",
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(130f, 16f), new Vector2(1240f, 28f),
                new Color(0.04f, 0.06f, 0.09f, 0.76f));
            _controlsHintBar = bar.gameObject;

            var txt = CreateText(bar, "HintText", new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(1220f, 26f), 13, FontStyle.Normal, TextAnchor.MiddleCenter, new Color(0.76f, 0.83f, 0.92f));
            txt.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            txt.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            txt.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            txt.text = "WASD 驾驶/步行  |  F 上下车/抢天津街车  |  空格 刹车 · Shift 手刹漂移  |  G 跨河任务  |  N 白昼/黄昏/海河夜景  |  M 雷达缩放  |  T/Y/R 通缉  |  H 隐藏提示";
        }

        private static RectTransform CreatePanel(Transform parent, string name,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 size, Color col)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.AddComponent<Image>();
            img.color = col;
            return rt;
        }

        private Text CreateText(Transform parent, string name, Vector2 anchorTopRight, Vector2 pos,
            Vector2 size, int fontSize, FontStyle style, TextAnchor align, Color col)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorTopRight;
            rt.anchorMax = anchorTopRight;
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var txt = go.AddComponent<Text>();
            txt.font = UiFont;
            txt.fontSize = fontSize;
            txt.fontStyle = style;
            txt.alignment = align;
            txt.color = col;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            return txt;
        }

        public void ShowBanner(string title, string subtitle, Color accentColor, float duration = 3.2f)
        {
            if (_bannerPanel == null) return;
            _bannerTitleText.text = title;
            _bannerSubText.text = subtitle;
            _bannerTitleText.color = accentColor;
            if (_bannerAccentBar != null) _bannerAccentBar.color = accentColor;
            _bannerTimer = duration;
            _bannerPanel.SetActive(true);
        }

        private void Update()
        {
            if (Graph == null) Graph = GameBootstrap.Graph;
            if (Player == null) Player = PlayerController.Instance;
            if (Wanted == null) Wanted = WantedSystem.Instance;

            if (Input.GetKeyDown(KeyCode.H) && _controlsHintBar != null)
                _controlsHintBar.SetActive(!_controlsHintBar.activeSelf);

            UpdateTopRightStatus();
            UpdateMissionCard();
            UpdateBottomRightTelemetry();
            UpdateCenterOverlays();
        }

        private void UpdateTopRightStatus()
        {
            int lvl = Wanted != null ? Mathf.Clamp(Wanted.Level, 0, 3) : 0;
            _starsText.text = new string('★', lvl) + new string('☆', 3 - lvl);
            if (lvl > 0)
            {
                bool red = Mathf.FloorToInt(Time.time * 5.5f) % 2 == 0;
                _starsText.color = red ? new Color(1f, 0.30f, 0.28f) : new Color(0.38f, 0.72f, 1f);
            }
            else
            {
                _starsText.color = new Color(0.45f, 0.50f, 0.58f);
            }

            int cash = GameSessionManager.Instance != null ? GameSessionManager.Instance.Cash : 1500;
            _cashText.text = $"¥ {cash:N0}";

            var dnc = DayNightController.Instance;
            if (dnc != null)
            {
                int hh = Mathf.FloorToInt(dnc.TimeOfDay);
                int mm = Mathf.FloorToInt((dnc.TimeOfDay - hh) * 60f);
                _timePhaseText.text = $"{hh:D2}:{mm:D2} · {dnc.CurrentPhaseName}";
            }
            else
            {
                _timePhaseText.text = "15:00 · 晴朗白昼";
            }

            string blocked = Wanted != null ? Wanted.BlockedBridgeName : null;
            _blockadeTagText.text = !string.IsNullOrEmpty(blocked)
                ? $"⚠ 警方封桥路障：{blocked}"
                : (lvl > 0 ? "警方巡逻搜捕中 · 驶入绿标安全屋可整备消星" : "津门平安 · 自由漫游态");
            _blockadeTagText.color = !string.IsNullOrEmpty(blocked)
                ? new Color(1f, 0.38f, 0.36f)
                : new Color(0.62f, 0.72f, 0.82f);
        }

        private void UpdateMissionCard()
        {
            var mm = MissionManager.Instance;
            if (mm == null || mm.Missions.Count == 0)
            {
                _missionCardRect.gameObject.SetActive(false);
                return;
            }
            _missionCardRect.gameObject.SetActive(true);

            if (mm.IsMissionActive)
            {
                _missionTitleText.text = mm.ActiveMission.Title;
                int sec = Mathf.Max(0, Mathf.CeilToInt(mm.RemainingTime));
                _missionTimerText.text = $"{sec / 60:D2}:{sec % 60:D2}";
                _missionTimerText.color = sec <= 25 ? new Color(1f, 0.30f, 0.30f) : Color.white;

                Vector3 pPos = Player != null
                    ? (Player.Vehicle != null ? Player.Vehicle.transform.position : Player.transform.position)
                    : Vector3.zero;
                float dist = Vector3.Distance(pPos, mm.CurrentObjectivePos);
                _missionGoalText.text = $"目标：{mm.CurrentObjectiveLabel} ({dist:F0}m)\n赏金：¥{mm.ActiveMission.CashReward:N0} · 跟随左下角金色 GPS 路线";
            }
            else
            {
                _missionTitleText.text = "海河跨河急件委托";
                _missionTimerText.text = $"已完成 {mm.CompletedMissionCount}";
                _missionTimerText.color = new Color(0.55f, 0.88f, 0.65f);
                _missionGoalText.text = "按 [G] 键立即接取跨河突围任务，或驾车驶入街区金色光柱";
            }
        }

        private void UpdateBottomRightTelemetry()
        {
            CarController car = Player != null ? Player.Vehicle : null;
            float speed = car != null ? car.SpeedKmh : 0f;
            _speedValueText.text = Mathf.RoundToInt(speed).ToString();

            if (car != null)
            {
                _vehicleNameText.text = string.IsNullOrEmpty(car.DisplayName) ? "津门座驾" : car.DisplayName;
                float hpRatio = car.MaxHealth > 0f ? Mathf.Clamp01(car.Health / car.MaxHealth) : 1f;
                _hpFillImage.rectTransform.localScale = new Vector3(hpRatio, 1f, 1f);
                _hpFillImage.color = hpRatio > 0.5f
                    ? new Color(0.22f, 0.92f, 0.54f)
                    : (hpRatio > 0.25f ? new Color(1f, 0.72f, 0.18f) : new Color(1f, 0.22f, 0.24f));
            }
            else
            {
                _vehicleNameText.text = "步行 · 按 F 抢街车";
                _hpFillImage.rectTransform.localScale = new Vector3(1f, 1f, 1f);
                _hpFillImage.color = new Color(0.38f, 0.62f, 0.85f);
            }

            _streetLookupTimer -= Time.deltaTime;
            if (_streetLookupTimer <= 0f && Player != null)
            {
                _streetLookupTimer = 0.30f;
                Vector3 pPos = car != null ? car.transform.position : Player.transform.position;
                string road = Graph != null ? (Graph.FindNearestRoadName(pPos, 68f) ?? "海河沿岸街区") : "海河沿岸街区";
                string elev = pPos.y > 7.5f ? $"二层高架 +{pPos.y:F1}m"
                            : (pPos.y > 2.2f ? $"跨河桥面 +{pPos.y:F1}m"
                            : (pPos.y < -1.8f ? $"地下隧道 {pPos.y:F1}m" : "地面层"));
                _cachedStreetDisplay = $"{road} · {elev}";
            }
            _streetBadgeText.text = _cachedStreetDisplay;
        }

        private void UpdateCenterOverlays()
        {
            if (_bannerPanel != null && _bannerPanel.activeSelf)
            {
                _bannerTimer -= Time.deltaTime;
                if (_bannerTimer <= 0f) _bannerPanel.SetActive(false);
            }

            var gsm = GameSessionManager.Instance;
            if (_bustedMeterPanel != null)
            {
                float bp = gsm != null ? gsm.BustedProgress : 0f;
                bool show = bp > 0.04f;
                if (_bustedMeterPanel.activeSelf != show) _bustedMeterPanel.SetActive(show);
                if (show && _bustedFillImage != null)
                    _bustedFillImage.rectTransform.localScale = new Vector3(Mathf.Clamp01(bp), 1f, 1f);
            }
        }
    }
}

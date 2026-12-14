using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace TianjinGTA
{
    /// <summary>
    /// 昼夜光影控制器（N 键切换「晴朗白昼 → 落日黄昏 → 海河夜景」）。
    /// 运行时启动阶段将共享材质克隆为内存实例后再调节发光与颜色，避免直接改写磁盘上的 .mat 资产。
    /// </summary>
    [ExecuteAlways]
    public class DayNightController : MonoBehaviour
    {
        public static DayNightController Instance { get; private set; }

        [Range(0f, 24f)]
        public float TimeOfDay = 15.0f;
        public bool AutoCycle = false;
        public float AutoCycleHoursPerSecond = 0.08f;

        [Header("场景引用（可自动绑定）")]
        public Light SunLight;
        public Volume GlobalVolume;
        public Material WaterMaterial;
        public Material EyeGoldMaterial;
        public Material BridgeNeonMaterial;
        public Material StreetLampGlowMaterial;
        public Material StorefrontMaterial;
        public Material SkylineCrownMaterial;
        public Material[] BuildingMaterials;

        private static readonly float[] PresetHours = { 15.0f, 18.2f, 21.5f };
        private int _presetIndex = 0;
        private bool _runtimeCloned;
        private readonly List<Material> _ownedRuntimeMaterials = new List<Material>();
        private VolumeProfile _ownedRuntimeProfile;

        public float NightFactor { get; private set; }

        public string CurrentPhaseName
        {
            get
            {
                if (TimeOfDay >= 19.6f || TimeOfDay < 5.5f) return "海河夜景";
                if (TimeOfDay >= 17.2f && TimeOfDay < 19.6f) return "落日黄昏";
                if (TimeOfDay >= 5.5f && TimeOfDay < 7.5f) return "津门晨曦";
                return "晴朗白昼";
            }
        }

        private void OnEnable()
        {
            Instance = this;
            AutoBindReferences();
            if (Application.isPlaying)
                EnsureRuntimeClones();
            ApplyLightingForHour(TimeOfDay);
        }

        private void OnDisable()
        {
            if (Instance == this) Instance = null;
        }

        private void OnDestroy()
        {
            for (int i = 0; i < _ownedRuntimeMaterials.Count; i++)
            {
                if (_ownedRuntimeMaterials[i] != null)
                    Destroy(_ownedRuntimeMaterials[i]);
            }
            _ownedRuntimeMaterials.Clear();

            if (_ownedRuntimeProfile != null)
            {
                Destroy(_ownedRuntimeProfile);
                _ownedRuntimeProfile = null;
            }
        }

        /// <summary>
        /// Play 模式下克隆一份运行时材质与 VolumeProfile，只改内存副本，磁盘上的 .mat / .asset 零变动。
        /// </summary>
        private void EnsureRuntimeClones()
        {
            if (_runtimeCloned || !Application.isPlaying) return;
            _runtimeCloned = true;

            var map = new Dictionary<Material, Material>();
            Material CloneIfNeeded(Material src)
            {
                if (src == null) return null;
                if (map.TryGetValue(src, out var existing)) return existing;
                var clone = new Material(src) { name = src.name };
                map[src] = clone;
                _ownedRuntimeMaterials.Add(clone);
                return clone;
            }

            WaterMaterial = CloneIfNeeded(WaterMaterial);
            EyeGoldMaterial = CloneIfNeeded(EyeGoldMaterial);
            BridgeNeonMaterial = CloneIfNeeded(BridgeNeonMaterial);
            StreetLampGlowMaterial = CloneIfNeeded(StreetLampGlowMaterial);
            StorefrontMaterial = CloneIfNeeded(StorefrontMaterial);
            SkylineCrownMaterial = CloneIfNeeded(SkylineCrownMaterial);
            if (BuildingMaterials != null)
            {
                for (int i = 0; i < BuildingMaterials.Length; i++)
                    BuildingMaterials[i] = CloneIfNeeded(BuildingMaterials[i]);
            }

            if (map.Count > 0)
            {
                var renderers = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
                for (int i = 0; i < renderers.Length; i++)
                {
                    var shared = renderers[i].sharedMaterials;
                    bool changed = false;
                    for (int m = 0; m < shared.Length; m++)
                    {
                        if (shared[m] != null && map.TryGetValue(shared[m], out var cloned))
                        {
                            shared[m] = cloned;
                            changed = true;
                        }
                    }
                    if (changed) renderers[i].sharedMaterials = shared;
                }
            }

            if (GlobalVolume != null && GlobalVolume.sharedProfile != null)
            {
                // 访问 GlobalVolume.profile 会由 URP 自动实例化运行时副本，避免改动 sharedProfile 资产
                _ownedRuntimeProfile = GlobalVolume.profile;
            }
        }

        public void AutoBindReferences()
        {
            if (SunLight == null)
            {
                var sunGo = GameObject.Find("Sun");
                if (sunGo != null) SunLight = sunGo.GetComponent<Light>();
            }
            if (GlobalVolume == null)
            {
                GlobalVolume = Object.FindAnyObjectByType<Volume>();
            }

            bool needMats = WaterMaterial == null || BuildingMaterials == null || BuildingMaterials.Length == 0;
            if (!needMats) return;

            var bldList = new List<Material>();
            var renderers = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            for (int i = 0; i < renderers.Length; i++)
            {
                var shared = renderers[i].sharedMaterials;
                for (int m = 0; m < shared.Length; m++)
                {
                    var mat = shared[m];
                    if (mat == null) continue;
                    string n = mat.name;
                    if (n == "Water" && WaterMaterial == null) WaterMaterial = mat;
                    else if (n == "EyeGold" && EyeGoldMaterial == null) EyeGoldMaterial = mat;
                    else if (n == "BridgeNeon" && BridgeNeonMaterial == null) BridgeNeonMaterial = mat;
                    else if (n == "StreetLampGlow" && StreetLampGlowMaterial == null) StreetLampGlowMaterial = mat;
                    else if (n == "Storefront" && StorefrontMaterial == null) StorefrontMaterial = mat;
                    else if (n == "SkylineCrown" && SkylineCrownMaterial == null) SkylineCrownMaterial = mat;
                    else if (n.StartsWith("Bld_") && n != "Bld_Roof" && !bldList.Contains(mat)) bldList.Add(mat);
                }
            }
            if ((BuildingMaterials == null || BuildingMaterials.Length == 0) && bldList.Count > 0)
                BuildingMaterials = bldList.ToArray();
        }

        public void CycleNextPreset()
        {
            _presetIndex = (_presetIndex + 1) % PresetHours.Length;
            SetTimeOfDay(PresetHours[_presetIndex]);
        }

        public void SetTimeOfDay(float hour)
        {
            TimeOfDay = Mathf.Repeat(hour, 24f);
            AutoBindReferences();
            if (Application.isPlaying)
                EnsureRuntimeClones();
            ApplyLightingForHour(TimeOfDay);
        }

        private void Update()
        {
            if (!Application.isPlaying) return;

            if (Input.GetKeyDown(KeyCode.N))
                CycleNextPreset();

            if (AutoCycle)
            {
                TimeOfDay = Mathf.Repeat(TimeOfDay + AutoCycleHoursPerSecond * Time.deltaTime, 24f);
                ApplyLightingForHour(TimeOfDay);
            }
        }

        public void ApplyLightingForHour(float h)
        {
            float dusk = 0f;
            if (h >= 16.5f && h <= 20.0f)
                dusk = 1f - Mathf.Abs(h - 18.25f) / 1.75f;
            else if (h >= 5.0f && h <= 7.5f)
                dusk = 1f - Mathf.Abs(h - 6.25f) / 1.25f;
            dusk = Mathf.Clamp01(dusk);

            float night;
            if (h >= 20.0f || h <= 4.8f) night = 1f;
            else if (h > 17.4f && h < 20.0f) night = Mathf.SmoothStep(0f, 1f, (h - 17.4f) / 2.6f);
            else if (h > 4.8f && h < 7.2f) night = Mathf.SmoothStep(1f, 0f, (h - 4.8f) / 2.4f);
            else night = 0f;

            NightFactor = night;

            if (SunLight != null)
            {
                Color dayCol = new Color(1.00f, 0.95f, 0.86f);
                Color duskCol = new Color(1.00f, 0.54f, 0.24f);
                Color nightCol = new Color(0.36f, 0.50f, 0.78f);

                Color sunCol = Color.Lerp(dayCol, nightCol, night);
                sunCol = Color.Lerp(sunCol, duskCol, dusk * (1f - night * 0.65f));
                SunLight.color = sunCol;

                float intensity = Mathf.Lerp(1.36f, 0.26f, night);
                intensity = Mathf.Lerp(intensity, 1.08f, dusk * 0.6f);
                SunLight.intensity = intensity;

                float pitch = Mathf.Lerp(44f, 12f, dusk);
                if (night > 0.6f) pitch = Mathf.Lerp(pitch, 35f, (night - 0.6f) / 0.4f);
                float yaw = Mathf.Lerp(-128f, -94f, dusk);
                if (night > 0.5f) yaw = Mathf.Lerp(yaw, 38f, (night - 0.5f) / 0.5f);
                SunLight.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
            }

            Color skyDay = new Color(0.60f, 0.69f, 0.82f);
            Color skyDusk = new Color(0.72f, 0.43f, 0.34f);
            Color skyNight = new Color(0.05f, 0.08f, 0.15f);
            Color skyCol = Color.Lerp(Color.Lerp(skyDay, skyNight, night), skyDusk, dusk * 0.75f);

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = Color.Lerp(new Color(0.60f, 0.68f, 0.80f), new Color(0.14f, 0.19f, 0.32f), night);
            RenderSettings.ambientEquatorColor = Color.Lerp(
                Color.Lerp(new Color(0.48f, 0.47f, 0.45f), new Color(0.11f, 0.14f, 0.22f), night),
                new Color(0.56f, 0.34f, 0.24f), dusk * 0.7f);
            RenderSettings.ambientGroundColor = Color.Lerp(new Color(0.25f, 0.24f, 0.22f), new Color(0.06f, 0.07f, 0.10f), night);

            RenderSettings.fogColor = skyCol;
            var mainCam = Camera.main;
            if (mainCam != null)
            {
                mainCam.clearFlags = CameraClearFlags.SolidColor;
                mainCam.backgroundColor = skyCol;
            }

            if (WaterMaterial != null)
            {
                Color waterDay = new Color(0.08f, 0.25f, 0.38f);
                Color waterDusk = new Color(0.16f, 0.19f, 0.29f);
                Color waterNight = new Color(0.02f, 0.05f, 0.11f);
                Color wCol = Color.Lerp(Color.Lerp(waterDay, waterNight, night), waterDusk, dusk * 0.65f);
                SetBaseColor(WaterMaterial, wCol, Mathf.Lerp(0.84f, 0.62f, night));
            }

            float windowGlow = Mathf.Clamp01((night - 0.15f) / 0.75f + dusk * 0.28f);
            if (BuildingMaterials != null)
            {
                for (int i = 0; i < BuildingMaterials.Length; i++)
                {
                    var bm = BuildingMaterials[i];
                    if (bm == null) continue;
                    SetEmission(bm, GetBuildingWindowTint(bm.name) * windowGlow);
                }
            }

            float neonPower = Mathf.Lerp(0.20f, 1.0f, Mathf.Clamp01(night * 1.15f + dusk * 0.45f));
            if (EyeGoldMaterial != null)
                SetEmission(EyeGoldMaterial, new Color(3.1f, 1.80f, 0.42f) * neonPower);
            if (BridgeNeonMaterial != null)
                SetEmission(BridgeNeonMaterial, new Color(2.7f, 1.78f, 0.58f) * neonPower);
            if (StreetLampGlowMaterial != null)
                SetEmission(StreetLampGlowMaterial, new Color(3.3f, 2.35f, 1.05f) * Mathf.Clamp01(night * 1.25f + dusk * 0.5f));
            if (StorefrontMaterial != null)
            {
                float shopGlow = Mathf.Lerp(0.16f, 1.85f, Mathf.Clamp01(night * 1.1f + dusk * 0.55f));
                SetEmission(StorefrontMaterial, new Color(1.0f, 0.94f, 0.85f) * shopGlow);
            }
            if (SkylineCrownMaterial != null)
            {
                float crownGlow = Mathf.Lerp(0.12f, 1.0f, Mathf.Clamp01(night * 1.15f + dusk * 0.45f));
                SetEmission(SkylineCrownMaterial, new Color(1.25f, 2.25f, 3.10f) * crownGlow);
            }

            if (GlobalVolume != null)
            {
                var targetProfile = Application.isPlaying ? _ownedRuntimeProfile : GlobalVolume.sharedProfile;
                if (targetProfile != null && targetProfile.TryGet<Bloom>(out var bloom))
                {
                    bloom.intensity.overrideState = true;
                    bloom.intensity.value = Mathf.Lerp(0.32f, 1.15f, night);
                }
            }
        }

        private static Color GetBuildingWindowTint(string matName)
        {
            if (matName.Contains("Bld_3"))
                return new Color(1.05f, 1.24f, 1.52f);
            if (matName.Contains("Bld_1") || matName.Contains("Bld_4"))
                return new Color(1.75f, 1.32f, 0.72f);
            if (matName.Contains("Bld_2"))
                return new Color(1.30f, 1.38f, 1.55f);
            return new Color(1.55f, 1.26f, 0.84f);
        }

        private static void SetBaseColor(Material mat, Color col, float smoothness)
        {
            mat.color = col;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);
        }

        private static void SetEmission(Material mat, Color hdrEmission)
        {
            if (!mat.HasProperty("_EmissionColor")) return;
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", hdrEmission);
        }
    }
}

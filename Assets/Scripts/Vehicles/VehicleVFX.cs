using System.Collections.Generic;
using UnityEngine;

namespace TianjinGTA
{
    /// <summary>
    /// 车辆灯光与粒子特效控制器：刹车灯、夜间/隧道前大灯、警灯红蓝交替闪烁、手刹胎痕与低耐久车头烟雾。
    /// 所有灯光状态材质均为静态全局共享，避免车流频繁生成销毁时泄漏材质。
    /// </summary>
    public class VehicleVFX : MonoBehaviour
    {
        public CarController Car;
        public bool IsPolice;
        public Renderer[] TaillightRenderers;
        public Renderer[] HeadlightRenderers;
        public Renderer SirenRedRenderer;
        public Renderer SirenBlueRenderer;
        public Light SirenPointLight;
        public Light PlayerSpotLight;
        public TrailRenderer[] SkidTrails;

        private ParticleSystem _damageSmoke;
        private bool _isPlayerDriven;
        private float _strobePhase;

        private static Material s_tailIdleMat;
        private static Material s_tailBrakeMat;
        private static Material s_headOffMat;
        private static Material s_headOnMat;
        private static Material s_sirenOffMat;
        private static Material s_sirenRedOnMat;
        private static Material s_sirenBlueOnMat;
        private static Material s_sharedSkidMat;
        private static Material s_sharedSmokeMat;

        private static void EnsureSharedMaterials()
        {
            if (s_tailIdleMat != null) return;
            s_tailIdleMat = MaterialHelper.CreateLitMaterial("Tail_Idle", new Color(0.48f, 0.04f, 0.04f), 0.4f, true, new Color(0.35f, 0.02f, 0.02f));
            s_tailBrakeMat = MaterialHelper.CreateLitMaterial("Tail_Brake", new Color(1.0f, 0.12f, 0.08f), 0.6f, true, new Color(2.8f, 0.18f, 0.10f));
            s_headOffMat = MaterialHelper.CreateLitMaterial("Head_Off", new Color(0.78f, 0.80f, 0.84f), 0.7f);
            s_headOnMat = MaterialHelper.CreateLitMaterial("Head_On", new Color(1.0f, 0.96f, 0.86f), 0.8f, true, new Color(2.6f, 2.4f, 2.0f));
            s_sirenOffMat = MaterialHelper.CreateLitMaterial("Siren_Off", new Color(0.18f, 0.20f, 0.24f), 0.5f);
            s_sirenRedOnMat = MaterialHelper.CreateLitMaterial("Siren_Red", new Color(1f, 0.12f, 0.12f), 0.7f, true, new Color(3.6f, 0.18f, 0.15f));
            s_sirenBlueOnMat = MaterialHelper.CreateLitMaterial("Siren_Blue", new Color(0.12f, 0.38f, 1f), 0.7f, true, new Color(0.20f, 0.75f, 3.8f));
        }

        public static VehicleVFX EnsureAttached(CarController car)
        {
            if (car == null) return null;
            var existing = car.GetComponentInChildren<VehicleVFX>();
            if (existing != null) return existing;

            Transform vis = car.transform.Find("Visual") ?? car.transform;
            var heads = new List<Renderer>();
            var tails = new List<Renderer>();
            Renderer redR = null, blueR = null;
            foreach (var r in vis.GetComponentsInChildren<Renderer>())
            {
                if (r.name == "Headlight") heads.Add(r);
                else if (r.name == "Taillight") tails.Add(r);
                else if (r.name == "LightBar_Red") redR = r;
                else if (r.name == "LightBar_Blue") blueR = r;
            }

            bool isPolice = car.Archetype == VehicleKind.PoliceCruiser || car.GetComponent<PoliceCarAI>() != null;
            var vfx = vis.gameObject.AddComponent<VehicleVFX>();
            vfx.HeadlightRenderers = heads.ToArray();
            vfx.TaillightRenderers = tails.ToArray();
            vfx.SirenRedRenderer = redR;
            vfx.SirenBlueRenderer = blueR;
            vfx.SkidTrails = new[]
            {
                CreateWheelSkidTrail(car.transform, new Vector3(-0.86f, 0.04f, -1.32f)),
                CreateWheelSkidTrail(car.transform, new Vector3( 0.86f, 0.04f, -1.32f))
            };
            vfx.Initialize(car, isPolice);
            return vfx;
        }

        public void Initialize(CarController car, bool isPolice)
        {
            Car = car;
            IsPolice = isPolice;
            _strobePhase = Random.Range(0f, 10f);
            EnsureSharedMaterials();
        }

        public void SetPlayerDriven(bool driven)
        {
            _isPlayerDriven = driven;
            if (driven && PlayerSpotLight == null)
            {
                var lightGo = new GameObject("PlayerHeadlightBeam");
                lightGo.transform.SetParent(transform, false);
                lightGo.transform.localPosition = new Vector3(0f, 0.85f, 2.2f);
                lightGo.transform.localRotation = Quaternion.Euler(7f, 0f, 0f);
                PlayerSpotLight = lightGo.AddComponent<Light>();
                PlayerSpotLight.type = LightType.Spot;
                PlayerSpotLight.range = 52f;
                PlayerSpotLight.spotAngle = 68f;
                PlayerSpotLight.color = new Color(1.0f, 0.95f, 0.84f);
                PlayerSpotLight.intensity = 2.8f;
                PlayerSpotLight.shadows = LightShadows.None;
            }
            if (PlayerSpotLight != null && !driven)
                PlayerSpotLight.enabled = false;
        }

        private void EnsureSmokeSystem()
        {
            if (_damageSmoke != null) return;
            var go = new GameObject("DamageSmoke");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 0.95f, 1.55f);

            _damageSmoke = go.AddComponent<ParticleSystem>();
            var main = _damageSmoke.main;
            main.loop = true;
            main.startLifetime = 1.3f;
            main.startSpeed = 1.6f;
            main.startSize = 0.75f;
            main.maxParticles = 36;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startColor = new Color(0.25f, 0.25f, 0.26f, 0.55f);

            var emission = _damageSmoke.emission;
            emission.rateOverTime = 0f;

            var shape = _damageSmoke.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.35f;

            if (s_sharedSmokeMat == null)
            {
                var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? MaterialHelper.GetLitShader();
                s_sharedSmokeMat = new Material(sh) { color = new Color(0.28f, 0.28f, 0.30f, 0.6f) };
            }
            var psr = go.GetComponent<ParticleSystemRenderer>();
            if (psr != null) psr.sharedMaterial = s_sharedSmokeMat;
        }

        public static TrailRenderer CreateWheelSkidTrail(Transform parent, Vector3 localPos)
        {
            var go = new GameObject("SkidTrail");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

            var tr = go.AddComponent<TrailRenderer>();
            tr.time = 2.6f;
            tr.minVertexDistance = 0.35f;
            tr.startWidth = 0.24f;
            tr.endWidth = 0.20f;
            tr.alignment = LineAlignment.TransformZ;
            tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            tr.receiveShadows = false;
            tr.emitting = false;

            if (s_sharedSkidMat == null)
                s_sharedSkidMat = MaterialHelper.CreateLitMaterial("SkidMark", new Color(0.05f, 0.05f, 0.06f), 0.05f);
            tr.sharedMaterial = s_sharedSkidMat;
            return tr;
        }

        private void Update()
        {
            if (Car == null) Car = GetComponentInParent<CarController>();
            EnsureSharedMaterials();
            if (Car == null || s_tailIdleMat == null) return;

            bool braking = Car.BrakeInput || (Car.Throttle < -0.1f && Car.SignedForwardSpeed > 0.5f);
            if (TaillightRenderers != null)
            {
                var mat = braking ? s_tailBrakeMat : s_tailIdleMat;
                for (int i = 0; i < TaillightRenderers.Length; i++)
                    if (TaillightRenderers[i] != null) TaillightRenderers[i].sharedMaterial = mat;
            }

            bool nightOrTunnel = (DayNightController.Instance != null && DayNightController.Instance.NightFactor > 0.35f)
                              || Car.transform.position.y < -2.2f;
            if (HeadlightRenderers != null)
            {
                var hMat = nightOrTunnel ? s_headOnMat : s_headOffMat;
                for (int i = 0; i < HeadlightRenderers.Length; i++)
                    if (HeadlightRenderers[i] != null) HeadlightRenderers[i].sharedMaterial = hMat;
            }
            if (PlayerSpotLight != null)
                PlayerSpotLight.enabled = _isPlayerDriven && nightOrTunnel && !Car.IsWrecked;

            if (IsPolice)
            {
                bool sirenActive = WantedSystem.Instance == null || WantedSystem.Instance.Level > 0;
                if (sirenActive)
                {
                    float t = (Time.time + _strobePhase) * 7.5f;
                    bool redSide = Mathf.FloorToInt(t) % 2 == 0;
                    if (SirenRedRenderer != null) SirenRedRenderer.sharedMaterial = redSide ? s_sirenRedOnMat : s_sirenOffMat;
                    if (SirenBlueRenderer != null) SirenBlueRenderer.sharedMaterial = !redSide ? s_sirenBlueOnMat : s_sirenOffMat;
                    if (SirenPointLight != null)
                    {
                        SirenPointLight.enabled = true;
                        SirenPointLight.color = redSide ? new Color(1f, 0.15f, 0.15f) : new Color(0.15f, 0.45f, 1f);
                    }
                }
                else
                {
                    if (SirenRedRenderer != null) SirenRedRenderer.sharedMaterial = s_sirenOffMat;
                    if (SirenBlueRenderer != null) SirenBlueRenderer.sharedMaterial = s_sirenOffMat;
                    if (SirenPointLight != null) SirenPointLight.enabled = false;
                }
            }

            if (SkidTrails != null)
            {
                bool emitSkid = Car.IsGrounded && (Car.IsDrifting || (braking && Car.SpeedKmh > 45f));
                for (int i = 0; i < SkidTrails.Length; i++)
                    if (SkidTrails[i] != null) SkidTrails[i].emitting = emitSkid;
            }

            float hpRatio = Car.MaxHealth > 0f ? Car.Health / Car.MaxHealth : 1f;
            if (hpRatio < 0.48f)
            {
                EnsureSmokeSystem();
                var em = _damageSmoke.emission;
                em.rateOverTime = Car.IsWrecked ? 22f : Mathf.Lerp(14f, 4f, hpRatio / 0.48f);
                var main = _damageSmoke.main;
                main.startColor = Car.IsWrecked
                    ? new Color(0.10f, 0.10f, 0.11f, 0.80f)
                    : new Color(0.38f, 0.38f, 0.40f, 0.48f);
            }
            else if (_damageSmoke != null)
            {
                var em = _damageSmoke.emission;
                em.rateOverTime = 0f;
            }
        }
    }
}

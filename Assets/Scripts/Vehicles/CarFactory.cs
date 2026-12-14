using System.Collections.Generic;
using UnityEngine;

namespace TianjinGTA
{
    /// <summary>
    /// 用高精细程序化 3D 车身网格与 5 辐合金轮毂拼装 6 种天津特色车型：
    /// 改装宽体街跑、津门双拼色出租车、新能源网约轿跑、城市豪华 SUV、津城货运面包车、红蓝爆闪公安警车。
    /// 自动挂载 VehicleVFX（刹车灯、夜间前大灯、警灯爆闪、漂移胎痕、车损浓烟）与共享 PBR 材质缓存。
    /// </summary>
    public static class CarFactory
    {
        private static readonly Dictionary<string, Material> SharedMaterials = new Dictionary<string, Material>();
        private static PhysicsMaterial _sharedTirePhys;

        private static PhysicsMaterial GetTirePhysicsMaterial()
        {
            if (_sharedTirePhys != null) return _sharedTirePhys;
            _sharedTirePhys = new PhysicsMaterial("Tire")
            {
                dynamicFriction = 0f,
                staticFriction = 0f,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Minimum
            };
            return _sharedTirePhys;
        }

        private static Material GetSharedMaterial(string key, Color color, float smoothness = 0.25f,
                                                  bool emissive = false, Color emissionColor = default,
                                                  float metallic = 0f)
        {
            if (Application.isPlaying && SharedMaterials.TryGetValue(key, out var cached) && cached != null)
                return cached;

            var mat = MaterialHelper.CreateLitMaterial(key, color, smoothness, emissive, emissionColor, metallic);
            if (Application.isPlaying)
                SharedMaterials[key] = mat;
            return mat;
        }

        private static void RemoveCollider(GameObject go)
        {
            var col = go.GetComponent<Collider>();
            if (col == null) return;
            if (Application.isPlaying) Object.Destroy(col);
            else Object.DestroyImmediate(col);
        }

        public static CarController Create(string name, Transform parent, Color bodyColor, bool isPolice,
                                           Vector3 position, float yaw, Transform visualParent = null)
        {
            var spec = VehicleSpec.Get(isPolice ? VehicleKind.PoliceCruiser : VehicleKind.PlayerSport);
            if (!isPolice) spec.PrimaryColor = bodyColor;
            return CreateFromSpec(name, parent, spec, position, yaw, isPolice);
        }

        public static CarController CreateArchetype(string name, Transform parent, VehicleKind kind, int variant,
                                                    Vector3 position, float yaw, bool withSirenLight = false)
        {
            var spec = VehicleSpec.Get(kind, variant);
            return CreateFromSpec(name, parent, spec, position, yaw, withSirenLight);
        }

        private static CarController CreateFromSpec(string name, Transform parent, VehicleSpec spec,
                                                    Vector3 position, float yaw, bool addSirenPointLight)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.position = position;
            root.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            var rb = root.AddComponent<Rigidbody>();
            rb.mass = 1250f;
            rb.centerOfMass = new Vector3(0f, 0.28f, 0f);
            rb.linearDamping = 0f;
            rb.angularDamping = 4.5f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.constraints = RigidbodyConstraints.None;

            var box = root.AddComponent<BoxCollider>();
            box.size = new Vector3(1.88f, 1.02f, 4.24f);
            box.center = new Vector3(0f, 0.80f, 0f);
            box.material = GetTirePhysicsMaterial();

            var controller = root.AddComponent<CarController>();
            controller.Archetype = spec.Kind;
            controller.DisplayName = spec.DisplayName;
            controller.MaxSpeed = spec.MaxSpeed;
            controller.EnginePower = spec.EnginePower;
            controller.Grip = spec.Grip;
            controller.HandbrakeGrip = spec.HandbrakeGrip;
            controller.MaxHealth = spec.MaxHealth;
            controller.Health = spec.MaxHealth;

            BuildDetailedVisualHierarchy(controller, spec, addSirenPointLight);
            return controller;
        }

        private static void BuildDetailedVisualHierarchy(CarController controller, VehicleSpec spec, bool addSirenPointLight)
        {
            Transform root = controller.transform;
            var visual = new GameObject("Visual");
            visual.transform.SetParent(root, false);
            controller.SetVisual(visual.transform);

            // 高质感 PBR 车漆、深色高反光玻璃、金属镀铬、橡胶轮胎与运动合金轮毂材质
            float paintMetallic = (spec.Kind == VehicleKind.PlayerSport || spec.Kind == VehicleKind.RideShareEV) ? 0.42f : 0.24f;
            float paintSmooth = (spec.Kind == VehicleKind.CityVan) ? 0.62f : 0.86f;

            string bodyKey = $"CarPaint_{spec.Kind}_{ColorUtility.ToHtmlStringRGB(spec.PrimaryColor)}";
            var bodyMat = GetSharedMaterial(bodyKey, spec.PrimaryColor, paintSmooth, false, default, paintMetallic);
            string secKey = $"CarSec_{ColorUtility.ToHtmlStringRGB(spec.SecondaryColor)}";
            var secMat = GetSharedMaterial(secKey, spec.SecondaryColor, 0.72f, false, default, 0.16f);
            var trimMat = GetSharedMaterial("CarDarkTrim", new Color(0.10f, 0.11f, 0.13f), 0.34f, false, default, 0.10f);
            var chromeMat = GetSharedMaterial("CarChrome", new Color(0.84f, 0.87f, 0.90f), 0.90f, false, default, 0.88f);
            var glassMat = GetSharedMaterial("CarGlass", new Color(0.06f, 0.10f, 0.15f), 0.95f, false, default, 0.22f);

            // 车牌色板：新能源绿牌、公安白牌、普通津牌蓝牌
            Color plateColor = spec.Kind == VehicleKind.RideShareEV
                ? new Color(0.18f, 0.78f, 0.42f)
                : (spec.IsPolice ? new Color(0.92f, 0.93f, 0.95f) : new Color(0.10f, 0.34f, 0.78f));
            var plateMat = GetSharedMaterial($"CarPlate_{spec.Kind}", plateColor, 0.55f);

            var tireMat = GetSharedMaterial("CarTire", new Color(0.07f, 0.07f, 0.08f), 0.22f);
            var rimMat = GetSharedMaterial(
                spec.Kind == VehicleKind.PlayerSport ? "CarRimGunmetal" : "CarRimSilver",
                spec.Kind == VehicleKind.PlayerSport ? new Color(0.68f, 0.71f, 0.76f) : new Color(0.80f, 0.82f, 0.86f),
                0.86f, false, default, 0.85f);
            var caliperMat = GetSharedMaterial(
                spec.Kind == VehicleKind.PlayerSport ? "CarCaliperRed" : "CarCaliperSteel",
                spec.Kind == VehicleKind.PlayerSport ? new Color(0.88f, 0.12f, 0.10f) : new Color(0.45f, 0.48f, 0.52f),
                0.70f, false, default, 0.45f);
            var tailMat = GetSharedMaterial("CarTaillight", new Color(0.68f, 0.05f, 0.05f), 0.75f);

            // 1) 高精细雕塑 3D 车身 + 座舱 + 格栅/保险杠/后视镜/尾翼/防撞杠
            var bodyGo = new GameObject("SculptedBody");
            bodyGo.transform.SetParent(visual.transform, false);
            bodyGo.AddComponent<MeshFilter>().sharedMesh = VehicleMeshBuilder.GetOrBuildBodyMesh(spec.Kind);
            bodyGo.AddComponent<MeshRenderer>().sharedMaterials = new[]
            {
                bodyMat, secMat, trimMat, chromeMat, glassMat, plateMat
            };

            // 2) 出租车雕塑楔形发光顶灯箱
            if (spec.HasTaxiSign)
            {
                var signMat = GetSharedMaterial("TaxiSignGlow", new Color(1.0f, 0.92f, 0.52f), 0.75f, true, new Color(1.9f, 1.50f, 0.45f));
                var signBase = GameObject.CreatePrimitive(PrimitiveType.Cube);
                signBase.name = "TaxiSignBracket";
                signBase.transform.SetParent(visual.transform, false);
                signBase.transform.localPosition = new Vector3(0f, 1.54f, -0.18f);
                signBase.transform.localScale = new Vector3(0.76f, 0.05f, 0.30f);
                signBase.GetComponent<MeshRenderer>().sharedMaterial = trimMat;
                RemoveCollider(signBase);

                var sign = GameObject.CreatePrimitive(PrimitiveType.Cube);
                sign.name = "TaxiRoofSign";
                sign.transform.SetParent(visual.transform, false);
                sign.transform.localPosition = new Vector3(0f, 1.65f, -0.18f);
                sign.transform.localScale = new Vector3(0.68f, 0.18f, 0.22f);
                sign.GetComponent<MeshRenderer>().sharedMaterial = signMat;
                RemoveCollider(sign);
            }

            // 3) 四只 20 边倒角橡胶胎 + 5/6 辐高光合金轮毂 + 刹车卡钳
            float[] zs = { 1.40f, 1.40f, -1.32f, -1.32f };
            float[] xs = { -0.88f, 0.88f, -0.88f, 0.88f };
            bool sportRim = spec.Kind == VehicleKind.PlayerSport || spec.Kind == VehicleKind.RideShareEV || spec.Kind == VehicleKind.PoliceCruiser;
            Mesh wheelMeshL = VehicleMeshBuilder.GetOrBuildWheelMesh(rightSide: false, sportRim: sportRim);
            Mesh wheelMeshR = VehicleMeshBuilder.GetOrBuildWheelMesh(rightSide: true, sportRim: sportRim);

            var wheelTransforms = new Transform[4];
            var spinners = new WheelSpinner[4];
            for (int i = 0; i < 4; i++)
            {
                bool isRight = xs[i] > 0f;
                var wheel = new GameObject("Wheel" + i);
                wheel.transform.SetParent(visual.transform, false);
                wheel.transform.localPosition = new Vector3(xs[i], 0.36f, zs[i]);
                wheel.AddComponent<MeshFilter>().sharedMesh = isRight ? wheelMeshR : wheelMeshL;
                wheel.AddComponent<MeshRenderer>().sharedMaterials = new[] { tireMat, rimMat, caliperMat };

                var spinner = wheel.AddComponent<WheelSpinner>();
                spinner.FrontWheel = i < 2;
                spinner.CustomMeshAxleX = true;
                wheelTransforms[i] = wheel.transform;
                spinners[i] = spinner;
            }
            controller.Wheels = wheelTransforms;
            controller.WheelSpinners = spinners;

            // 4) 嵌入式锐利前大灯组（与前脸格栅齐平贴合）与贯穿/环绕尾灯组
            var headList = new List<Renderer>(3);
            var tailList = new List<Renderer>(3);
            float headZ = spec.Kind == VehicleKind.UrbanSUV ? 2.25f : (spec.Kind == VehicleKind.PlayerSport ? 2.22f : 2.22f);
            float headY = spec.Kind == VehicleKind.UrbanSUV ? 0.80f : (spec.Kind == VehicleKind.PlayerSport ? 0.56f : 0.67f);
            float headPitch = spec.Kind == VehicleKind.PlayerSport ? 12f : 6f;
            float tailZ = (spec.Kind == VehicleKind.UrbanSUV || spec.Kind == VehicleKind.CityVan) ? -2.23f : -2.20f;
            float tailY = spec.Kind == VehicleKind.UrbanSUV ? 0.94f : (spec.Kind == VehicleKind.CityVan ? 0.92f : 0.79f);

            for (int idx = 0; idx < 2; idx++)
            {
                int s = idx == 0 ? -1 : 1;
                // 熏黑大灯灯碗底座
                var bezel = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bezel.name = "HeadlightBezel";
                bezel.transform.SetParent(visual.transform, false);
                bezel.transform.localPosition = new Vector3(s * 0.56f, headY, headZ - 0.02f);
                bezel.transform.localRotation = Quaternion.Euler(headPitch, s * 14f, 0f);
                bezel.transform.localScale = spec.Kind == VehicleKind.PlayerSport
                    ? new Vector3(0.42f, 0.12f, 0.10f)
                    : new Vector3(0.40f, 0.15f, 0.10f);
                bezel.GetComponent<MeshRenderer>().sharedMaterial = trimMat;
                RemoveCollider(bezel);

                var head = GameObject.CreatePrimitive(PrimitiveType.Cube);
                head.name = "Headlight";
                head.transform.SetParent(visual.transform, false);
                head.transform.localPosition = new Vector3(s * 0.56f, headY, headZ + 0.02f);
                head.transform.localRotation = Quaternion.Euler(headPitch, s * 14f, 0f);
                head.transform.localScale = spec.Kind == VehicleKind.PlayerSport
                    ? new Vector3(0.36f, 0.075f, 0.06f)
                    : new Vector3(0.34f, 0.10f, 0.06f);
                var hr = head.GetComponent<MeshRenderer>();
                hr.sharedMaterial = chromeMat;
                headList.Add(hr);
                RemoveCollider(head);

                var tail = GameObject.CreatePrimitive(PrimitiveType.Cube);
                tail.name = "Taillight";
                tail.transform.SetParent(visual.transform, false);
                tail.transform.localPosition = new Vector3(s * 0.62f, tailY, tailZ);
                tail.transform.localRotation = Quaternion.Euler(0f, s * -10f, 0f);
                tail.transform.localScale = spec.Kind == VehicleKind.CityVan
                    ? new Vector3(0.15f, 0.42f, 0.09f)
                    : new Vector3(0.44f, 0.12f, 0.09f);
                var tr = tail.GetComponent<MeshRenderer>();
                tr.sharedMaterial = tailMat;
                tailList.Add(tr);
                RemoveCollider(tail);
            }

            // 街跑与新能源轿跑加装贯穿式 LED 尾灯条（刹车同步高亮）
            if (spec.Kind == VehicleKind.PlayerSport || spec.Kind == VehicleKind.RideShareEV)
            {
                var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bar.name = "Taillight";
                bar.transform.SetParent(visual.transform, false);
                bar.transform.localPosition = new Vector3(0f, tailY, tailZ - 0.01f);
                bar.transform.localScale = new Vector3(1.18f, 0.055f, 0.07f);
                var br = bar.GetComponent<MeshRenderer>();
                br.sharedMaterial = tailMat;
                tailList.Add(br);
                RemoveCollider(bar);
            }

            // 5) 警车流线型三段式红白蓝爆闪警灯排 + 动态点光
            Renderer sirenRedR = null, sirenBlueR = null;
            Light sirenLight = null;
            if (spec.IsPolice)
            {
                float barY = 1.60f;
                float barZ = -0.22f;

                var midMod = GameObject.CreatePrimitive(PrimitiveType.Cube);
                midMod.name = "LightBar_Center";
                midMod.transform.SetParent(visual.transform, false);
                midMod.transform.localPosition = new Vector3(0f, barY, barZ);
                midMod.transform.localScale = new Vector3(0.24f, 0.11f, 0.24f);
                midMod.GetComponent<MeshRenderer>().sharedMaterial = chromeMat;
                RemoveCollider(midMod);

                var redBar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                redBar.name = "LightBar_Red";
                redBar.transform.SetParent(visual.transform, false);
                redBar.transform.localPosition = new Vector3(-0.39f, barY, barZ);
                redBar.transform.localScale = new Vector3(0.50f, 0.12f, 0.25f);
                sirenRedR = redBar.GetComponent<MeshRenderer>();
                sirenRedR.sharedMaterial = tailMat;
                RemoveCollider(redBar);

                var blueBar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                blueBar.name = "LightBar_Blue";
                blueBar.transform.SetParent(visual.transform, false);
                blueBar.transform.localPosition = new Vector3(0.39f, barY, barZ);
                blueBar.transform.localScale = new Vector3(0.50f, 0.12f, 0.25f);
                sirenBlueR = blueBar.GetComponent<MeshRenderer>();
                sirenBlueR.sharedMaterial = secMat;
                RemoveCollider(blueBar);

                if (addSirenPointLight && Application.isPlaying)
                {
                    var lGo = new GameObject("SirenGlow");
                    lGo.transform.SetParent(visual.transform, false);
                    lGo.transform.localPosition = new Vector3(0f, barY + 0.35f, barZ);
                    sirenLight = lGo.AddComponent<Light>();
                    sirenLight.type = LightType.Point;
                    sirenLight.range = 15f;
                    sirenLight.intensity = 2.0f;
                    sirenLight.shadows = LightShadows.None;
                }
            }

            if (Application.isPlaying)
            {
                var vfx = visual.AddComponent<VehicleVFX>();
                vfx.TaillightRenderers = tailList.ToArray();
                vfx.HeadlightRenderers = headList.ToArray();
                vfx.SirenRedRenderer = sirenRedR;
                vfx.SirenBlueRenderer = sirenBlueR;
                vfx.SirenPointLight = sirenLight;
                vfx.SkidTrails = new[]
                {
                    VehicleVFX.CreateWheelSkidTrail(root, new Vector3(-0.88f, 0.04f, -1.32f)),
                    VehicleVFX.CreateWheelSkidTrail(root, new Vector3( 0.88f, 0.04f, -1.32f))
                };
                vfx.Initialize(controller, spec.IsPolice);
            }
        }
    }
}

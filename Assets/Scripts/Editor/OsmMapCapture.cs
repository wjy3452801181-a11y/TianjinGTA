using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace TianjinGTA.EditorTools
{
    /// <summary>
    /// HaiheOSM.unity 离线多视角批量截图工具（输出至 Docs/）。
    /// </summary>
    public static class OsmMapCapture
    {
        private const string ScenePath = "Assets/Scenes/HaiheOSM.unity";
        private const string OutDir = "Docs";

        [MenuItem("TianjinGTA/2. 生成白昼与夜景预览截图 (Capture HaiheOSM Docs)")]
        public static void CaptureAll()
        {
            try
            {
                Directory.CreateDirectory(OutDir);
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                QualitySettings.shadowDistance = 450f;

                var dnc = UnityEngine.Object.FindAnyObjectByType<DayNightController>();
                if (dnc != null) dnc.SetTimeOfDay(15.0f);

                CaptureTopDown();

                CapturePerspective("osm_view_天津之眼_三岔河口_双层金钢桥.png",
                    new Vector3(-1360f, 175f, 1820f), new Vector3(-850f, 25f, 1220f), 50f);

                CapturePerspective("osm_view_双层金钢桥_古文化街.png",
                    new Vector3(-560f, 52f, 915f), new Vector3(-725f, 12f, 1065f), 54f);

                CapturePerspective("osm_view_解放桥_世纪钟_津湾广场.png",
                    new Vector3(455f, 165f, -990f), new Vector3(565f, 14f, -690f), 54f);

                CapturePerspective("osm_view_意式风情区_北安桥_津塔.png",
                    new Vector3(-660f, 185f, -490f), new Vector3(120f, 35f, -1010f), 52f);

                // 街景特写：由于座驾统一在运行时生成，离线截图时临时在出生点放一辆车拍完即销毁
                var boot = UnityEngine.Object.FindAnyObjectByType<GameBootstrap>();
                var graph = boot != null && boot.GraphAsset != null ? RoadGraph.FromAsset(boot.GraphAsset) : null;
                GameBootstrap.ComputeInitialSpawnPose(graph, out Vector3 carPos, out float carYaw);
                var tempCar = CarFactory.CreateArchetype("TempPreviewCar", null, VehicleKind.PlayerSport, 0, carPos, carYaw);
                try
                {
                    Vector3 cp = tempCar.transform.position;
                    Vector3 fwd = tempCar.transform.forward;
                    Vector3 right = tempCar.transform.right;
                    CapturePerspective("osm_closeup_街景座驾与津湾建筑细节.png",
                        cp + fwd * 5.2f + right * 3.8f + Vector3.up * 2.1f,
                        cp + Vector3.up * 0.9f - fwd * 1.2f, 44f);
                }
                finally
                {
                    if (tempCar != null) UnityEngine.Object.DestroyImmediate(tempCar.gameObject);
                }

                if (dnc != null)
                {
                    dnc.SetTimeOfDay(21.5f);

                    CapturePerspective("osm_night_解放桥_津湾广场_津塔夜景.png",
                        new Vector3(710f, 125f, -640f), new Vector3(360f, 22f, -960f), 56f);

                    CapturePerspective("osm_night_天津之眼_金钢桥夜景.png",
                        new Vector3(-930f, 95f, 1340f), new Vector3(-1140f, 45f, 1610f), 56f);

                    dnc.SetTimeOfDay(15.0f);
                }

                AssetDatabase.Refresh();
                Debug.Log("[OsmMapCapture] 8 张白昼与夜景预览图已输出至 Docs/");
                if (Application.isBatchMode) EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError("[OsmMapCapture] 失败: " + e);
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }

        private static void CaptureTopDown()
        {
            var cam = MakeCamera(postFx: false);
            cam.orthographic = false;
            cam.fieldOfView = 20f;
            cam.nearClipPlane = 500f;
            cam.farClipPlane = 14000f;
            cam.transform.position = new Vector3(0f, 10850f, 0f);
            cam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            cam.backgroundColor = new Color(0.08f, 0.09f, 0.11f);
            bool prevFog = RenderSettings.fog;
            RenderSettings.fog = false;
            Render(cam, "osm_city_topdown.png", 2048, 2048);
            RenderSettings.fog = prevFog;
            UnityEngine.Object.DestroyImmediate(cam.gameObject);
        }

        private static void CapturePerspective(string fileName, Vector3 pos, Vector3 lookAt, float fov)
        {
            var cam = MakeCamera(postFx: true);
            cam.orthographic = false;
            cam.fieldOfView = fov;
            cam.transform.position = pos;
            cam.transform.rotation = Quaternion.LookRotation((lookAt - pos).normalized, Vector3.up);
            cam.backgroundColor = RenderSettings.fogColor;
            Render(cam, fileName, 1600, 900);
            UnityEngine.Object.DestroyImmediate(cam.gameObject);
        }

        private static Camera MakeCamera(bool postFx)
        {
            var go = new GameObject("OsmCaptureCamera");
            var cam = go.AddComponent<Camera>();
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 6500f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.allowHDR = true;
            cam.allowMSAA = true;
            var uacd = cam.GetUniversalAdditionalCameraData();
            if (uacd != null) uacd.renderPostProcessing = postFx;
            return cam;
        }

        private static void Render(Camera cam, string fileName, int w, int h)
        {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            cam.targetTexture = rt;
            cam.Render();

            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;

            string path = Path.Combine(OutDir, fileName);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Debug.Log($"[OsmMapCapture] 写出 {path}");
            cam.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
        }
    }
}

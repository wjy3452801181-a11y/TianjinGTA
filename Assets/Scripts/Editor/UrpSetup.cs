using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace TianjinGTA.EditorTools
{
    /// <summary>
    /// M1.1 Unity 6 URP 自动配置与旧材质无损升级器。
    /// </summary>
    public static class UrpSetup
    {
        private const string SettingsDir = "Assets/Settings";
        private const string RendererPath = "Assets/Settings/TianjinURP_Renderer.asset";
        private const string PipelinePath = "Assets/Settings/TianjinURP.asset";

        [MenuItem("TianjinGTA/0. 初始化或修复 URP 管线配置 (Setup URP)")]
        public static UniversalRenderPipelineAsset EnsureUrpConfigured()
        {
            if (!Directory.Exists(SettingsDir))
                Directory.CreateDirectory(SettingsDir);

            var rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (rendererData == null)
            {
                rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
                ResourceReloader.ReloadAllNullIn(rendererData, UniversalRenderPipelineAsset.packagePath);
                AssetDatabase.CreateAsset(rendererData, RendererPath);
            }

            var urpAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            if (urpAsset == null)
            {
                urpAsset = UniversalRenderPipelineAsset.Create(rendererData);
                AssetDatabase.CreateAsset(urpAsset, PipelinePath);
            }

            urpAsset.msaaSampleCount = 4;
            urpAsset.shadowDistance = 380f;
            urpAsset.shadowCascadeCount = 3;
            urpAsset.supportsHDR = true;
            EditorUtility.SetDirty(urpAsset);

            GraphicsSettings.defaultRenderPipeline = urpAsset;
            int qLevels = QualitySettings.names.Length;
            int prevLevel = QualitySettings.GetQualityLevel();
            for (int i = 0; i < qLevels; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = urpAsset;
            }
            QualitySettings.SetQualityLevel(prevLevel, false);
            QualitySettings.renderPipeline = urpAsset;

            UpgradeLegacyMaterialsInFolder("Assets/Materials");
            AssetDatabase.SaveAssets();
            Debug.Log("[UrpSetup] Unity 6 URP (17.3.0) 已激活并完成材质兼容升级。");
            return urpAsset;
        }

        public static void UpgradeLegacyMaterialsInFolder(string folder)
        {
            if (!Directory.Exists(folder)) return;
            var urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null) return;

            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { folder });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null) continue;
                if (mat.shader != null && mat.shader.name == "Universal Render Pipeline/Lit") continue;

                Color col = mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor")
                          : (mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.gray);
                float smooth = mat.HasProperty("_Glossiness") ? mat.GetFloat("_Glossiness") : 0.18f;
                bool emissive = mat.IsKeywordEnabled("_EMISSION");
                Color emCol = emissive && mat.HasProperty("_EmissionColor") ? mat.GetColor("_EmissionColor") : Color.black;

                mat.shader = urpLit;
                MaterialHelper.ApplyLitProperties(mat, col, smooth, emissive, emCol);
                EditorUtility.SetDirty(mat);
            }
        }
    }
}

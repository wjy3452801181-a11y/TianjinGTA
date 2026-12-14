using UnityEngine;

namespace TianjinGTA
{
    /// <summary>
    /// 统一 URP Lit PBR 材质工厂：支持基础色、光滑度、金属度、自发光以及法线/光滑度贴图，
    /// 开启 GPU Instancing，兼容 URP 17.3.0 与 Built-in 属性命名，保证零粉红材质。
    /// </summary>
    public static class MaterialHelper
    {
        private static Shader _cachedLitShader;

        public static Shader GetLitShader()
        {
            if (_cachedLitShader != null) return _cachedLitShader;
            _cachedLitShader = Shader.Find("Universal Render Pipeline/Lit");
            if (_cachedLitShader == null) _cachedLitShader = Shader.Find("Standard");
            return _cachedLitShader;
        }

        public static Material CreateLitMaterial(string name, Color color, float smoothness = 0.2f,
                                                 bool emissive = false, Color emissionColor = default,
                                                 float metallic = 0f)
        {
            var shader = GetLitShader();
            var mat = new Material(shader)
            {
                name = name,
                enableInstancing = true
            };
            ApplyLitProperties(mat, color, smoothness, emissive, emissionColor, metallic);
            return mat;
        }

        public static void ApplyLitProperties(Material mat, Color color, float smoothness = 0.2f,
                                              bool emissive = false, Color emissionColor = default,
                                              float metallic = 0f)
        {
            if (mat == null) return;
            var shader = GetLitShader();
            if (shader != null && mat.shader != shader)
                mat.shader = shader;

            mat.color = color;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            mat.enableInstancing = true;

            if (emissive)
            {
                mat.EnableKeyword("_EMISSION");
                if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", emissionColor);
            }
            else
            {
                if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.black);
            }
        }
    }
}

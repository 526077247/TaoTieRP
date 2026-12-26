using UnityEngine;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
    public static class SMAATextures
    {
        // Raw search R8 followed by area RG8. Retain RGBA32 sampling on all backends.
        const int SearchSize = 64 * 16, AreaSize = 160 * 560;
        static Texture2D areaTex, searchTex;
        public static Texture2D AreaTex { get { EnsureCreated(); return areaTex; } }
        public static Texture2D SearchTex { get { EnsureCreated(); return searchTex; } }

        static TextAsset Tables
        {
            get
            {
#if UNITY_EDITOR
                return UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(AssetPath);
#else
                return (GraphicsSettings.currentRenderPipeline as TaoTieRenderPipelineAsset)?.smaaTables;
#endif
            }
        }

#if UNITY_EDITOR
        public const string AssetPath = "Packages/com.taotie.render-pipelines/Runtime/SMAA.bytes";
#endif
        internal static bool Available => (areaTex && searchTex) || Tables;

        public static void EnsureCreated()
        {
            if (areaTex && searchTex) return;
            var tables = Tables;
            if (!tables) return;
            var bytes = tables.GetData<byte>();
            if (bytes.Length != SearchSize + AreaSize * 2)
                throw new System.InvalidOperationException("Invalid SMAA lookup tables");
            Dispose();
            searchTex = new Texture2D(64, 16, TextureFormat.R8, false, true)
            {
                name = "SMAA SearchTex", filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
            };
            searchTex.SetPixelData(bytes, 0);
            searchTex.Apply(false);

            areaTex = new Texture2D(160, 560, TextureFormat.RGBA32, false, true)
            {
                name = "SMAA AreaTex", filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
            };
            var pixels = areaTex.GetRawTextureData<Color32>();
            for (int i = 0, j = SearchSize; i < AreaSize; i++, j += 2)
                pixels[i] = new Color32(bytes[j], bytes[j + 1], 0, 255);
            areaTex.Apply(false);
        }

        public static void Dispose()
        {
            CoreUtils.Destroy(areaTex);
            CoreUtils.Destroy(searchTex);
            areaTex = searchTex = null;
        }
    }
}

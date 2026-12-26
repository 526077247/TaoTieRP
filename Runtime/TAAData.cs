using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace TaoTie.RenderPipelines
{
    public class TAACameraData
    {
        public RTHandle historyRT;
        internal RTHandle nextHistory;
        public Matrix4x4 prevViewProjMatrix;
        public int frameIndex;
        public bool hasHistory;
        public bool prevOrthographic;

        static readonly Dictionary<Camera, TAACameraData> dataMap = new();

        public static TAACameraData Get(Camera camera)
        {
            if (!dataMap.TryGetValue(camera, out var data))
            {
                data = new TAACameraData();
                dataMap[camera] = data;
            }
            return data;
        }

        public static void Cleanup(Camera camera)
        {
            if (dataMap.TryGetValue(camera, out var data))
            {
                data.ReleaseHistory();
                dataMap.Remove(camera);
            }
        }

        public static void CleanupAll()
        {
            foreach (var data in dataMap.Values) data.ReleaseHistory();
            dataMap.Clear();
        }

        void ReleaseHistory()
        {
            historyRT?.Release();
            nextHistory?.Release();
            historyRT = nextHistory = null;
            hasHistory = false;
        }

        public void EnsureHistoryTexture(int width, int height, bool useHDR)
        {
            var format = PostFXEffect.ColorFormatFor(useHDR);
            if (historyRT != null && nextHistory != null && historyRT.rt && nextHistory.rt &&
                historyRT.rt.IsCreated() && nextHistory.rt.IsCreated() &&
                historyRT.rt.width == width && historyRT.rt.height == height &&
                historyRT.rt.graphicsFormat == format) return;

            ReleaseHistory();
            historyRT = RTHandles.Alloc(width, height, colorFormat: format, filterMode: FilterMode.Bilinear,
                wrapMode: TextureWrapMode.Clamp, name: "TAA History A");
            nextHistory = RTHandles.Alloc(width, height, colorFormat: format, filterMode: FilterMode.Bilinear,
                wrapMode: TextureWrapMode.Clamp, name: "TAA History B");
        }

        float jitterScale = 1.0f;

        public Vector2 GetJitter()
        {
            // URP-style Halton sequence: skip index 0 for shadow stability, wrap at 1024
            int index = (frameIndex & 1023) + 1;
            return new Vector2(
                (Halton(index, 2) - 0.5f) * jitterScale,
                (Halton(index, 3) - 0.5f) * jitterScale
            );
        }

        public void SetJitterScale(float scale)
        {
            jitterScale = Mathf.Clamp01(scale);
        }

        static float Halton(int index, int radix)
        {
            float result = 0f;
            float f = 1f;
            while (index > 0)
            {
                f /= radix;
                result += f * (index % radix);
                index /= radix;
            }
            return result;
        }

        public void AdvanceFrame()
        {
            (historyRT, nextHistory) = (nextHistory, historyRT);
            frameIndex++;
            hasHistory = true;
        }
    }
}

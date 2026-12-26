using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace TaoTie.RenderPipelines
{
    // Assign each row to a single worker. Overlapping lights can never race on a word.
    [BurstCompile]
    struct TileCullJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<int4> bounds;
        public int lightCount, stride, wordsPerTile;
        [NativeDisableParallelForRestriction] public NativeArray<uint> masks;

        public void Execute(int y)
        {
            int start = y * stride * wordsPerTile;
            for (int j = 0; j < stride * wordsPerTile; j++) masks[start + j] = 0;
            for (int i = 0; i < lightCount; i++)
            {
                int4 b = bounds[i];
                if (y < b.y || y > b.w) continue;
                uint bit = 1u << (i & 31);
                int offset = start + (i >> 5);
                for (int x = b.x; x <= b.z; x++) masks[offset + x * wordsPerTile] |= bit;
            }
        }
    }
}

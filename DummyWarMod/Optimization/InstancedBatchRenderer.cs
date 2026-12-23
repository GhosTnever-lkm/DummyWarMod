using UnityEngine;
using UnityEngine.Rendering;

namespace DummyWarMod.Optimization
{
    /// <summary>
    /// Zero-GameObject GPU Instanced batch renderer (up to 1023 instances per single draw call).
    /// Cuts draw call overhead dramatically on Intel UHD Graphics while preserving full visual fidelity.
    /// </summary>
    public sealed class InstancedBatchBucket
    {
        public const int MaxPerBatch = 1023;

        private readonly Mesh mesh;
        private readonly Material material;
        private readonly Matrix4x4[] matrices;
        private readonly Vector4[] colors;
        private readonly MaterialPropertyBlock propBlock;
        private readonly ShadowCastingMode shadows;
        private readonly bool receiveShadows;
        private readonly int colorPropId;
        private int count;

        public int Count => count;

        public InstancedBatchBucket(
            Mesh sharedMesh,
            Material sharedMaterial,
            int capacity = 256,
            ShadowCastingMode shadowMode = ShadowCastingMode.Off,
            bool recvShadows = false)
        {
            mesh = sharedMesh;
            material = sharedMaterial;
            if (material != null) material.enableInstancing = true;
            int cap = Mathf.Clamp(capacity, 16, MaxPerBatch);
            matrices = new Matrix4x4[cap];
            colors = new Vector4[cap];
            propBlock = new MaterialPropertyBlock();
            shadows = shadowMode;
            receiveShadows = recvShadows;
            colorPropId = Shader.PropertyToID("_Color");
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static bool IsFinite(in Matrix4x4 m)
        {
            return IsFinite(m.m00) && IsFinite(m.m01) && IsFinite(m.m02) && IsFinite(m.m03)
                && IsFinite(m.m10) && IsFinite(m.m11) && IsFinite(m.m12) && IsFinite(m.m13)
                && IsFinite(m.m20) && IsFinite(m.m21) && IsFinite(m.m22) && IsFinite(m.m23)
                && IsFinite(m.m30) && IsFinite(m.m31) && IsFinite(m.m32) && IsFinite(m.m33);
        }

        private static bool IsFinite(in Color c)
        {
            return IsFinite(c.r) && IsFinite(c.g) && IsFinite(c.b) && IsFinite(c.a);
        }

        public void BeginFrame()
        {
            count = 0;
        }

        public void Clear()
        {
            count = 0;
            propBlock?.Clear();
        }

        public bool Submit(Matrix4x4 trs, Color color)
        {
            if (count >= matrices.Length) return false;
            if (!IsFinite(in trs) || !IsFinite(in color)) return false;
            matrices[count] = trs;
            colors[count] = new Vector4(color.r, color.g, color.b, color.a);
            count++;
            return true;
        }

        public void Render()
        {
            if (count <= 0 || mesh == null || material == null || propBlock == null) return;
            int drawCount = count <= matrices.Length ? count : matrices.Length;
            propBlock.Clear();
            propBlock.SetVectorArray(colorPropId, colors);
            Graphics.DrawMeshInstanced(
                mesh,
                0,
                material,
                matrices,
                drawCount,
                propBlock,
                shadows,
                receiveShadows);
        }
    }
}

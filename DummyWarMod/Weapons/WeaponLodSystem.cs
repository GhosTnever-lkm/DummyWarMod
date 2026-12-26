using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace DummyWarMod.Weapons
{
    /// <summary>
    /// Distance levels for ModelArt weapons and attachments carried by every soldier.
    /// The loader registers each close-up submesh with its `.dwlod` copies; this system swaps
    /// <see cref="MeshFilter.sharedMesh"/> on carried rifles by screen distance
    /// (<see cref="WeaponLodModel"/>), hides parts folded away at the far level and turns
    /// their shadows off there. Meshes and materials are shared, so nothing is allocated per frame:
    /// a few rifles are re-checked each frame and child lists are rebuilt only on weapon or attachment changes.
    /// A mesh replaced by another system (stripped optic, short drum magazine) is never touched.
    /// </summary>
    public sealed class WeaponLodSystem : MonoBehaviour
    {
        private sealed class Chain
        {
            public Mesh[] Levels; // [0] close model; null = hidden at that level
            public bool Contains(Mesh m)
            {
                for (int i = 0; i < Levels.Length; i++) if (Levels[i] == m && m != null) return true;
                return false;
            }
            public Mesh At(int level) => Levels[Math.Min(level, Levels.Length - 1)];
        }

        private sealed class Slot
        {
            public MeshFilter Filter;
            public MeshRenderer Renderer;
            public Chain Chain;
            public bool HiddenByLod;
            public bool ShadowsByLod;
            public ShadowCastingMode Shadows;
        }

        private sealed class Tracked
        {
            public CarriedRifle Rifle;
            public Transform Transform;
            public readonly List<Slot> Slots = new List<Slot>(12);
            public int Level;
            public bool Dirty = true;
        }

        private const int FramesPerSweep = 6;

        private static readonly Dictionary<Mesh, Chain> chains = new Dictionary<Mesh, Chain>();
        private static readonly Dictionary<CarriedRifle, Tracked> index = new Dictionary<CarriedRifle, Tracked>();
        private static readonly List<Tracked> rifles = new List<Tracked>(64);
        private static WeaponLodSystem instance;
        private static int cursor;
        private static bool loweredAny;

        /// <summary>Registered close-up meshes (for logs and the perf HUD).</summary>
        public static int RegisteredMeshes { get; private set; }
        /// <summary>Rifles currently drawn at level 1 / level 2 (telemetry).</summary>
        public static int MidCount { get; private set; }
        public static int FarCount { get; private set; }

        private static bool Enabled => ModConfig.WeaponModelLod == null || ModConfig.WeaponModelLod.Value;

        /// <summary>Links a close-up mesh with its distance copies (null entry = hidden at that level).</summary>
        internal static void Register(Mesh close, Mesh[] far)
        {
            if (close == null || far == null || far.Length == 0) return;
            var levels = new Mesh[far.Length + 1];
            levels[0] = close;
            Array.Copy(far, 0, levels, 1, far.Length);
            var chain = new Chain { Levels = levels };
            chains[close] = chain;
            for (int i = 0; i < far.Length; i++) if (far[i] != null) chains[far[i]] = chain;
            RegisteredMeshes++;
        }

        /// <summary>Distance copies still to be built for one loaded `.dwmesh`, a little each frame so loading a new gun adds no hitch.</summary>
        internal sealed class PendingLevels
        {
            public string Path;
            public string Tag;
            public ExternalWeaponMeshLoader.SubmeshAsset[] Assets;
            public bool[] Wood, Tangents;
            public int Magazine = -1;
            public Vector3 Pivot;
            public WeaponLodPart[][] Parts;
            public int Next;
            public bool Failed;
        }

        private static readonly Queue<PendingLevels> pending = new Queue<PendingLevels>();

        /// <summary>Queues `.dwlod` copies for a freshly loaded body. Nothing happens when the file is absent.</summary>
        internal static void Queue(PendingLevels job)
        {
            if (job == null || job.Assets == null || string.IsNullOrEmpty(job.Path) || !System.IO.File.Exists(job.Path)) return;
            pending.Enqueue(job);
            EnsureInstance();
        }

        /// <summary>One step of the oldest job: read the file, or build both levels of one submesh. True when that job finished.</summary>
        private static void StepPending()
        {
            PendingLevels job = pending.Peek();
            try
            {
                if (job.Parts == null)
                {
                    byte[] bytes = System.IO.File.ReadAllBytes(job.Path);
                    if (!WeaponLodFile.TryParse(bytes, job.Assets.Length, out job.Parts, out string error))
                    {
                        Plugin.Log?.LogWarning($"[WeaponLod] Ignored {System.IO.Path.GetFileName(job.Path)}: {error}");
                        job.Failed = true;
                    }
                }
                else
                {
                    int s = job.Next++;
                    ExternalWeaponMeshLoader.SubmeshAsset sub = job.Assets[s];
                    if (sub != null && sub.Mesh != null)
                    {
                        var far = new Mesh[job.Parts.Length];
                        for (int l = 0; l < far.Length; l++)
                            far[l] = BuildMesh(job, s, l, job.Parts[l][s]);
                        sub.Lods = far;
                        Register(sub.Mesh, far);
                    }
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("WeaponLodSystem.StepPending", ex);
                job.Failed = true;
            }
            if (job.Failed || (job.Parts != null && job.Next >= job.Assets.Length))
            {
                pending.Dequeue();
                if (!job.Failed)
                {
                    // Rifles already carrying this gun pick the new chains up on their next visit.
                    for (int i = 0; i < rifles.Count; i++) rifles[i].Dirty = true;
                }
            }
        }

        private static Mesh BuildMesh(PendingLevels job, int s, int level, WeaponLodPart part)
        {
            if (part == null) return null;
            int n = part.VertexCount;
            var v = new Vector3[n];
            var nr = new Vector3[n];
            var uv = new Vector2[n];
            float[] p = part.Positions, q = part.Normals, t = part.Uvs;
            bool mag = s == job.Magazine;
            for (int i = 0, a = 0, b = 0; i < n; i++, a += 3, b += 2)
            {
                var pos = new Vector3(p[a], p[a + 1], p[a + 2]);
                v[i] = mag ? pos - job.Pivot : pos;
                var nn = new Vector3(q[a], q[a + 1], q[a + 2]);
                nr[i] = nn.sqrMagnitude < 1e-10f ? Vector3.up : nn.normalized;
                uv[i] = job.Wood[s] ? ExternalWeaponMeshLoader.WoodUv(pos) : new Vector2(t[b], t[b + 1]);
            }
            var tris = new int[n];
            for (int i = 0; i < n; i++) tris[i] = i;
            var mesh = new Mesh { name = job.Tag + "_Sub" + s + "_Lod" + (level + 1), hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = v;
            mesh.normals = nr;
            mesh.uv = uv;
            if (job.Tangents[s]) mesh.SetTangents(ExternalWeaponMeshLoader.BuildTangents(v, nr, uv));
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>The close-up mesh for any registered level, or the mesh itself.</summary>
        public static Mesh CloseMeshOf(Mesh mesh)
        {
            if (mesh != null && chains.TryGetValue(mesh, out Chain c)) return c.Levels[0];
            return mesh;
        }

        /// <summary>Forget every chain. Call before the loader destroys its meshes; rifles go back to the close model.</summary>
        internal static void ClearRegistry()
        {
            for (int i = 0; i < rifles.Count; i++) RestoreFull(rifles[i]);
            chains.Clear();
            pending.Clear();
            rifles.Clear();
            index.Clear();
            RegisteredMeshes = 0;
            cursor = 0;
        }

        /// <summary>Re-reads the rifle's renderers on its next visit (weapon or attachments changed).</summary>
        public static void MarkDirty(CarriedRifle rifle)
        {
            if (rifle == null) return;
            EnsureInstance();
            if (!index.TryGetValue(rifle, out Tracked t))
            {
                t = new Tracked { Rifle = rifle, Transform = rifle.transform };
                index[rifle] = t;
                rifles.Add(t);
            }
            t.Dirty = true;
        }

        /// <summary>Puts the close model back on this rifle now, before another system reads or reshapes its meshes.</summary>
        public static void RestoreFull(CarriedRifle rifle)
        {
            if (rifle != null && index.TryGetValue(rifle, out Tracked t)) RestoreFull(t);
        }

        private static void RestoreFull(Tracked t)
        {
            if (t.Level != 0) Apply(t, 0);
        }

        private static void EnsureInstance()
        {
            if (instance != null) return;
            var go = new GameObject("DummyWar_WeaponLod");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<WeaponLodSystem>();
        }

        private void Update()
        {
            if (pending.Count > 0) StepPending();
            int count = rifles.Count;
            if (count == 0) return;
            if (!Enabled)
            {
                if (loweredAny)
                {
                    for (int i = 0; i < count; i++) RestoreFull(rifles[i]);
                    loweredAny = false;
                    MidCount = FarCount = 0;
                }
                return;
            }
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;
            Vector3 eye = cam.transform.position;
            ScopeSight scope = ScopeSight.Current;
            float zoom = scope != null && scope.Live ? ScopeSight.Magnifying : 1f;
            float bias = ModConfig.LodBias != null ? ModConfig.LodBias.Value : 1f;
            float fov = cam.fieldOfView;

            int budget = WeaponLodModel.VisitBudget(count, FramesPerSweep);
            for (int k = 0; k < budget && rifles.Count > 0; k++)
            {
                if (cursor >= rifles.Count) cursor = 0;
                Tracked t = rifles[cursor];
                if (t.Rifle == null || t.Transform == null)
                {
                    // Swap-remove; the cursor now points at the moved entry.
                    RemoveDeadKeys();
                    rifles[cursor] = rifles[rifles.Count - 1];
                    rifles.RemoveAt(rifles.Count - 1);
                    continue;
                }
                cursor++;
                try
                {
                    if (t.Dirty) Rescan(t);
                    float d = (t.Transform.position - eye).magnitude;
                    int level = WeaponLodModel.Select(t.Level, WeaponLodModel.EffectiveDistance(d, fov, zoom, bias), 2);
                    if (level != t.Level) Apply(t, level);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("WeaponLodSystem.Update", ex);
                    t.Dirty = true;
                }
            }
            if (Time.frameCount % 30 == 0) CountLevels();
        }

        private static readonly List<CarriedRifle> deadKeys = new List<CarriedRifle>(8);

        private static void RemoveDeadKeys()
        {
            // Destroyed Unity objects compare equal to null but keep their dictionary slot.
            deadKeys.Clear();
            foreach (var kv in index) if (kv.Key == null) deadKeys.Add(kv.Key);
            for (int i = 0; i < deadKeys.Count; i++) index.Remove(deadKeys[i]);
            deadKeys.Clear();
        }

        private static void CountLevels()
        {
            int mid = 0, far = 0;
            for (int i = 0; i < rifles.Count; i++)
            {
                if (rifles[i].Level == 1) mid++;
                else if (rifles[i].Level == 2) far++;
            }
            MidCount = mid; FarCount = far;
        }

        private static void Rescan(Tracked t)
        {
            t.Dirty = false;
            List<Slot> old = t.Slots.Count > 0 ? new List<Slot>(t.Slots) : null;
            t.Slots.Clear();
            MeshFilter[] filters = t.Rifle.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter mf = filters[i];
                if (mf == null || mf.sharedMesh == null || !chains.TryGetValue(mf.sharedMesh, out Chain chain)) continue;
                MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                if (mr == null) continue;
                var slot = new Slot { Filter = mf, Renderer = mr, Chain = chain, Shadows = mr.shadowCastingMode };
                if (old != null)
                {
                    // Keep what this system changed on renderers that survived the rebuild.
                    for (int j = 0; j < old.Count; j++)
                    {
                        if (old[j].Renderer != mr) continue;
                        slot.HiddenByLod = old[j].HiddenByLod;
                        slot.ShadowsByLod = old[j].ShadowsByLod;
                        if (old[j].ShadowsByLod) slot.Shadows = old[j].Shadows;
                        break;
                    }
                }
                t.Slots.Add(slot);
            }
            int level = t.Level;
            t.Level = -1;
            Apply(t, Math.Max(0, level));
        }

        private static void Apply(Tracked t, int level)
        {
            for (int i = 0; i < t.Slots.Count; i++)
            {
                Slot s = t.Slots[i];
                if (s.Filter == null || s.Renderer == null) continue;
                Mesh current = s.Filter.sharedMesh;
                if (!s.Chain.Contains(current)) continue; // replaced by another system: leave it alone
                Mesh target = s.Chain.At(level);
                if (target == null)
                {
                    if (s.Renderer.enabled) { s.Renderer.enabled = false; s.HiddenByLod = true; }
                }
                else
                {
                    if (current != target) s.Filter.sharedMesh = target;
                    if (s.HiddenByLod) { s.Renderer.enabled = true; s.HiddenByLod = false; }
                }
                if (level >= 2)
                {
                    if (!s.ShadowsByLod && s.Renderer.shadowCastingMode != ShadowCastingMode.Off)
                    {
                        s.Shadows = s.Renderer.shadowCastingMode;
                        s.Renderer.shadowCastingMode = ShadowCastingMode.Off;
                        s.ShadowsByLod = true;
                    }
                }
                else if (s.ShadowsByLod)
                {
                    s.Renderer.shadowCastingMode = s.Shadows;
                    s.ShadowsByLod = false;
                }
            }
            t.Level = level;
            if (level > 0) loweredAny = true;
        }

        private void OnDestroy()
        {
            for (int i = 0; i < rifles.Count; i++) RestoreFull(rifles[i]);
            if (instance == this) instance = null;
        }

        [HarmonyPatch(typeof(CarriedRifle), nameof(CarriedRifle.SetWeapon))]
        private static class Patch_SetWeapon_Track
        {
            private static void Postfix(CarriedRifle __instance) => MarkDirty(__instance);
        }

        [HarmonyPatch(typeof(CarriedRifle), nameof(CarriedRifle.Drop))]
        private static class Patch_Drop_Full
        {
            // The loose collider is sized from the receiver mesh bounds.
            private static void Prefix(CarriedRifle __instance) => RestoreFull(__instance);
        }

        [HarmonyPatch(typeof(WeaponModSystem), nameof(WeaponModSystem.ApplyAttachments))]
        private static class Patch_Attachments_Track
        {
            // The stripper matches kit meshes by identity, so it must see the close model.
            private static void Prefix(CarriedRifle rifle) => RestoreFull(rifle);
            private static void Postfix(CarriedRifle rifle) => MarkDirty(rifle);
        }
    }
}

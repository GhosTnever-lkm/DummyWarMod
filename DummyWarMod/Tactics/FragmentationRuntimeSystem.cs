using System;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics.TerminalBallistics;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Runtime system for 3D Blast Overpressure, Indoor Barotrauma Amplification,
    /// and Cover-Attenuated Fragmentation accelerated via Rust v280 (dw_batch_fragmentation_eval).
    /// Zero-GC scratch buffers, hooked cleanly into ReconstructionDemo.Detonate.
    /// </summary>
    public sealed class FragmentationRuntimeSystem : MonoBehaviour
    {
        public static FragmentationRuntimeSystem Instance { get; private set; }

        private const int MaxBatchTargets = 128;
        private readonly float[] targetXyzCov = new float[MaxBatchTargets * 4];
        private readonly float[] outFragDmg = new float[MaxBatchTargets];
        private readonly float[] outOverp = new float[MaxBatchTargets];
        private readonly float[] targetDistScratch = new float[MaxBatchTargets];
        // Same exclusions as wall impacts: ignore-raycast, ragdoll bodies and internal anatomy.
        private const int CoverMask = ~((1 << 2) | (1 << 8) | AnatomyZoneCollider.AnatomyLayerMask);
        private readonly float[] targetIncidenceScratch = new float[MaxBatchTargets];
        private readonly CombatBrain[] targetScratch = new CombatBrain[MaxBatchTargets];

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
        }

        private void OnDestroy()
        {
            Array.Clear(targetScratch, 0, targetScratch.Length);
            if (Instance == this) Instance = null;
        }

        private static bool Blocked(Vector3 origin, Vector3 point)
        {
            Vector3 delta = point - origin;
            float length = delta.magnitude;
            return length > 0.02f && Physics.Raycast(origin, delta / length, out _, length, CoverMask, QueryTriggerInteraction.Ignore);
        }

        public void ProcessBlastFragmentation(Vector3 center, float radius, float power)
        {
            if (float.IsNaN(center.x) || float.IsInfinity(center.x) || float.IsNaN(center.y) || float.IsInfinity(center.y) || float.IsNaN(center.z) || float.IsInfinity(center.z)) return;
            if (float.IsNaN(radius) || float.IsInfinity(radius) || float.IsNaN(power) || float.IsInfinity(power)) return;
            if (radius <= 0.2f || power <= 0.1f) return;

            // Notify immersion (tinnitus/threat arc) & counter-battery scatter
            CombatImmersionSystem.Instance?.NotifyBlast(center, power);
            SquadTacticsExtSystem.Instance?.NotifyArtilleryImpact(center);

            var brains = CombatBrain.All;
            if (brains == null || brains.Count == 0) return;

            float maxCheckSq = (radius * 1.35f) * (radius * 1.35f);
            Vector3 origin = center + Vector3.up * 0.05f;
            int count = 0;

            for (int i = 0; i < brains.Count && count < MaxBatchTargets; i++)
            {
                CombatBrain b = brains[i];
                if (b == null || !b.Alive || b.Body == null || b.Body.Body == null || b.Body.Body.Pelvis == null || b.Body.Body.Pelvis.Body == null)
                    continue;

                var rag = b.Body.Body;
                Vector3 pelvis = rag.Pelvis.Body.position;
                Vector3 pos = rag.Chest != null && rag.Chest.Body != null ? rag.Chest.Body.position : pelvis + Vector3.up * 0.45f;
                Vector3 diff = pos - center;
                float dSq = diff.sqrMagnitude;
                if (!(dSq < maxCheckSq)) continue;

                // Sample the actual pose, including prone targets and partial cover.
                float dist = Mathf.Sqrt(dSq);
                Vector3 dir = dist > 0.01f ? diff / dist : Vector3.forward;
                bool chestBlocked = Blocked(origin, pos);
                bool headBlocked = rag.Head != null && rag.Head.Body != null ? Blocked(origin, rag.Head.Body.position) : chestBlocked;
                float cover01 = FragmentationModel.SampleCover(Blocked(origin, pelvis), chestBlocked, headBlocked);
                float horizCos = Mathf.Clamp(Mathf.Sqrt(Mathf.Max(0f, 1f - dir.y * dir.y)), 0.15f, 1.0f);

                int tb = count * 4;
                targetXyzCov[tb] = pos.x;
                targetXyzCov[tb + 1] = pos.y;
                targetXyzCov[tb + 2] = pos.z;
                targetXyzCov[tb + 3] = cover01;
                targetDistScratch[count] = dist;
                targetIncidenceScratch[count] = horizCos;
                targetScratch[count] = b;
                count++;
            }

            if (count == 0) return;

            int acousticEnv = DynamicWeatherAndAcousticsSystem.Instance != null
                ? (int)DynamicWeatherAndAcousticsSystem.Instance.CurrentAcoustics.Environment
                : 0;
            float indoorMult = FragmentationModel.GetIndoorBarotraumaMultiplier(acousticEnv);

            // Rust v280 SIMD batch evaluation (overpressure + baseline frag check)
            NativeRustBridge.BatchFragmentationEval(
                center.x, center.y, center.z, radius, power, indoorMult,
                targetXyzCov, count, outFragDmg, outOverp);

            for (int i = 0; i < count; i++)
            {
                CombatBrain b = targetScratch[i];
                targetScratch[i] = null;
                if (b == null || !b.Alive || b.Body == null) continue;

                float dist = targetDistScratch[i];
                float cover01 = targetXyzCov[i * 4 + 3];
                float incidenceCos = targetIncidenceScratch[i];

                bool armored = TacticalReflectionCache.TargetPlateRef != null && TacticalReflectionCache.TargetPlateRef(b.Body);
                var trauma = FragmentationModel.ResolveBatchHit(outFragDmg[i], outOverp[i], dist,
                    cover01, incidenceCos, acousticEnv, armored, out bool canDismember);

                if (trauma.BleedMlPerSec > 0f || trauma.TriggersPneumothorax)
                {
                    DeepPhysiologyRuntime.Instance?.RegisterBlastTrauma(
                        b.Body,
                        trauma.BleedMlPerSec,
                        trauma.TriggersPneumothorax,
                        trauma.Overpressure01 * 0.7f);
                }

                if ((trauma.CausesKnockdown || canDismember) && b.Body.Body != null && b.Body.Body.Pelvis != null && b.Body.Body.Pelvis.Body != null)
                {
                    Vector3 push = b.Body.Body.Pelvis.Body.position - center;
                    push.y = 0.35f;
                    if (push.sqrMagnitude > 0.01f)
                    {
                        float impulse = 12f + trauma.Overpressure01 * 22f + (canDismember ? 8f : 0f);
                        b.Body.Body.Pelvis.Body.AddForce(push.normalized * impulse, ForceMode.Impulse);
                    }
                }
            }
        }
    }

    [HarmonyPatch(typeof(ReconstructionDemo), nameof(ReconstructionDemo.Detonate))]
    internal static class Patch_ReconstructionDemo_Detonate_Fragmentation
    {
        private static void Postfix(Vector3 centre, float power, float fragments)
        {
            if (float.IsNaN(power) || float.IsInfinity(power) || float.IsNaN(fragments) || float.IsInfinity(fragments)) return;
            float radius = Mathf.Clamp(power * 1.15f + fragments * 0.08f, 3.5f, 16f);
            FragmentationRuntimeSystem.Instance?.ProcessBlastFragmentation(centre, radius, power);
        }
    }
}

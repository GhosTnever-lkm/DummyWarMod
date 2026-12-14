using System;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Simulation;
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
        private readonly CombatBrain[] targetScratch = new CombatBrain[MaxBatchTargets];

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void ProcessBlastFragmentation(Vector3 center, float radius, float power)
        {
            if (radius <= 0.2f || power <= 0.1f) return;

            // Notify immersion (tinnitus/threat arc) & counter-battery scatter
            CombatImmersionSystem.Instance?.NotifyBlast(center, power);
            SquadTacticsExtSystem.Instance?.NotifyArtilleryImpact(center);

            var brains = CombatBrain.All;
            if (brains == null || brains.Count == 0) return;

            float maxCheckSq = (radius * 1.4f) * (radius * 1.4f);
            int count = 0;

            for (int i = 0; i < brains.Count && count < MaxBatchTargets; i++)
            {
                CombatBrain b = brains[i];
                if (b == null || !b.Alive || b.Body == null || b.Body.Body == null || b.Body.Body.Pelvis == null || b.Body.Body.Pelvis.Body == null)
                    continue;

                Vector3 pos = b.Body.Body.Pelvis.Body.position + Vector3.up * 0.45f;
                Vector3 diff = pos - center;
                float dSq = diff.sqrMagnitude;
                if (dSq > maxCheckSq || dSq < 0.01f) continue;

                // Real cover check: walls / sandbags block shrapnel up to 92%
                float dist = Mathf.Sqrt(dSq);
                float cover01 = Physics.Raycast(center + Vector3.up * 0.25f, diff / dist, Mathf.Max(0.15f, dist - 0.55f)) ? 0.95f : 0.0f;

                int tb = count * 4;
                targetXyzCov[tb] = pos.x;
                targetXyzCov[tb + 1] = pos.y;
                targetXyzCov[tb + 2] = pos.z;
                targetXyzCov[tb + 3] = cover01;
                targetScratch[count] = b;
                count++;
            }

            if (count == 0) return;

            int acousticEnv = DynamicWeatherAndAcousticsSystem.Instance != null
                ? (int)DynamicWeatherAndAcousticsSystem.Instance.CurrentAcoustics.Environment
                : 0;
            float indoorMult = FragmentationModel.GetIndoorBarotraumaMultiplier(acousticEnv);

            // Rust v280 SIMD batch evaluation
            NativeRustBridge.BatchFragmentationEval(
                center.x, center.y, center.z, radius, power, indoorMult,
                targetXyzCov, count, outFragDmg, outOverp);

            for (int i = 0; i < count; i++)
            {
                CombatBrain b = targetScratch[i];
                targetScratch[i] = null;
                if (b == null || !b.Alive || b.Body == null) continue;

                var trauma = FragmentationModel.ComputeTargetTrauma(outFragDmg[i], outOverp[i], hasBodyArmor: false);
                if (trauma.BleedMlPerSec > 0f || trauma.TriggersPneumothorax)
                {
                    DeepPhysiologyRuntime.Instance?.RegisterBlastTrauma(
                        b.Body,
                        trauma.BleedMlPerSec,
                        trauma.TriggersPneumothorax,
                        trauma.Overpressure01 * 0.7f);
                }

                if (trauma.CausesKnockdown && b.Body.Body != null && b.Body.Body.Pelvis != null && b.Body.Body.Pelvis.Body != null)
                {
                    Vector3 push = b.Body.Body.Pelvis.Body.position - center;
                    push.y = 0.35f;
                    if (push.sqrMagnitude > 0.01f)
                        b.Body.Body.Pelvis.Body.AddForce(push.normalized * (12f + trauma.Overpressure01 * 22f), ForceMode.Impulse);
                }
            }
        }
    }

    [HarmonyPatch(typeof(ReconstructionDemo), nameof(ReconstructionDemo.Detonate))]
    internal static class Patch_ReconstructionDemo_Detonate_Fragmentation
    {
        private static void Postfix(Vector3 centre, float power, float fragments)
        {
            float radius = Mathf.Clamp(power * 1.15f + fragments * 0.08f, 3.5f, 16f);
            FragmentationRuntimeSystem.Instance?.ProcessBlastFragmentation(centre, radius, power);
        }
    }
}

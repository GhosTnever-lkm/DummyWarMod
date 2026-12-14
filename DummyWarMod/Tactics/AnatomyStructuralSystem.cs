using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Weapons;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Block 3 Runtime System: Structural Anatomy & Impact-Dependent Dismemberment.
    /// Tracks independent bone/joint vs. soft-tissue integrity per limb segment so:
    /// - Rifle hits shatter bones/joints -> physically limp/flailing limb (ConfigurableJoint drive released),
    ///   weapon drop or leg collapse, without unnatural 1-shot severing.
    /// - Heavy calibers (.50 BMG / .338), point-blank shotguns, or cumulative follow-up shots tear through
    ///   remaining soft tissue -> full 7-layer dismemberment via BlastDismembermentSystem + stump counter-impulse.
    /// Bounded pool (max 48 tracked soldiers) for 8 GB RAM / Intel UHD safety.
    /// </summary>
    public sealed class AnatomyStructuralSystem : MonoBehaviour
    {
        public static AnatomyStructuralSystem Instance { get; private set; }

        private const int MaxTrackedSoldiers = 48;
        private const int SegmentSlotCount = 12; // 0..11 bilateral limbs + head

        private sealed class SoldierStructureBucket
        {
            public int TargetId;
            public ArenaTarget Target;
            public float LastTouchedAt;
            public readonly LimbSegmentIntegrity[] Segments = new LimbSegmentIntegrity[SegmentSlotCount];

            public void Reset(int id, ArenaTarget target, float now)
            {
                TargetId = id;
                Target = target;
                LastTouchedAt = now;
                for (int i = 0; i < SegmentSlotCount; i++)
                    Segments[i] = LimbSegmentIntegrity.CreateIntact();
            }
        }

        private readonly Dictionary<int, SoldierStructureBucket> buckets = new Dictionary<int, SoldierStructureBucket>(64);
        private readonly List<SoldierStructureBucket> pool = new List<SoldierStructureBucket>(MaxTrackedSoldiers);

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            ClearAll();
            if (Instance == this) Instance = null;
        }

        private void OnSceneUnloaded(Scene scene)
        {
            ClearAll();
        }

        public void ClearAll()
        {
            buckets.Clear();
            pool.Clear();
        }

        public void OnStructuralHit(ArenaTarget target, HitZone zone, Vector3 point, Vector3 direction, float energy)
        {
            if (ModConfig.EnableStructuralAnatomyOverhaul == null || !ModConfig.EnableStructuralAnatomyOverhaul.Value)
                return;
            if (target == null || target.Body == null || zone == null || zone.Lost || zone.Severed)
                return;
            if (PlayerSandboxController.IsProtectedPlayer(target))
                return;

            AnatomicalRegion reg = BodyDeformationSystem.MapRegion(zone.Region);
            if (!DismembermentModel.CanRegionDismember(reg))
                return;

            int segSlot = ComputeSegmentSlot(target.Body, zone);
            if (segSlot < 0 || segSlot >= SegmentSlotCount) return;

            SoldierStructureBucket bucket = GetOrCreateBucket(target);
            ref LimbSegmentIntegrity seg = ref bucket.Segments[segSlot];
            LimbStructuralState prevState = seg.State;

            // Detect joint proximity (ends of limb bone segment)
            Vector3 localPt = zone.transform.InverseTransformPoint(point);
            bool hitJoint = Mathf.Abs(localPt.y) > 0.11f;
            bool isShotgunClose = energy >= 1.75f && zone.Region != BodyRegion.Head && seg.HitCount >= 1 && energy < 2.75f;
            ImpactDamageKind kind = AnatomicalStructureModel.ClassifyImpactKind(energy, isBlast: false, isShotgunClose: isShotgunClose);

            LimbStructuralState nextState = AnatomicalStructureModel.ApplyStructuralImpact(
                ref seg, reg, kind, energy, hitJoint, isPointBlank: energy >= 2.2f);

            if (nextState == prevState && nextState != LimbStructuralState.Severed)
                return;

            RemainingBodyEffect fx = AnatomicalStructureModel.EvaluateRemainingBodyEffect(reg, nextState);

            // 1. Joint destroyed / partially torn -> release ConfigurableJoint motor so limb physically hangs/flails!
            if (fx.ReleaseJointMotor && nextState != LimbStructuralState.Severed && zone.Joint != null)
            {
                try
                {
                    zone.Joint.slerpDrive = new JointDrive
                    {
                        positionSpring = 0f,
                        positionDamper = fx.FlailJointDamper,
                        maximumForce = 6f
                    };
                }
                catch (Exception ex) { DummyWarMod.Diagnostics.ModDiagnostics.LogCaught("AnatomyStructuralSystem.ReleaseJointMotor", ex); }
            }

            // 2. Drop held weapon when arm articulation is destroyed
            if (fx.DropHeldWeapon && target.Brain != null && !target.Brain.PlayerControlled
                && target.Armed && target.Rifle != null)
            {
                WeaponDropPickupSystem.DropWeaponToWorld(target.Brain, target.Rifle,
                    Vector3.up * 0.35f + direction.normalized * 0.6f, autoSwitchNext: false);
            }

            // 3. Full severing -> invoke unified 7-layer BlastDismembermentSystem + stump counter-impulse
            if (nextState == LimbStructuralState.Severed)
            {
                bool severed = BlastDismembermentPatches.TryBallisticLimbDismemberment(
                    target, zone, point, direction, Mathf.Max(energy, 3.2f), boneShattered: true);

                if (severed && fx.StumpRecoilImpulse > 0.1f && zone.Joint != null && zone.Joint.connectedBody != null)
                {
                    Rigidbody parentRb = zone.Joint.connectedBody;
                    if (!parentRb.isKinematic)
                    {
                        Vector3 dirNorm = direction.sqrMagnitude > 1e-5f ? direction.normalized : Vector3.forward;
                        parentRb.AddForce(dirNorm * fx.StumpRecoilImpulse, ForceMode.Impulse);
                    }
                }
            }
        }

        private SoldierStructureBucket GetOrCreateBucket(ArenaTarget target)
        {
            int id = target.GetInstanceID();
            float now = Time.time;
            if (buckets.TryGetValue(id, out SoldierStructureBucket existing))
            {
                existing.LastTouchedAt = now;
                return existing;
            }

            SoldierStructureBucket b;
            if (pool.Count < MaxTrackedSoldiers)
            {
                b = new SoldierStructureBucket();
                pool.Add(b);
            }
            else
            {
                // Recycle oldest bucket
                b = pool[0];
                for (int i = 1; i < pool.Count; i++)
                {
                    if (pool[i].LastTouchedAt < b.LastTouchedAt) b = pool[i];
                }
                buckets.Remove(b.TargetId);
            }

            b.Reset(id, target, now);
            buckets[id] = b;
            return b;
        }

        private static int ComputeSegmentSlot(RagdollBody rag, HitZone zone)
        {
            if (zone == rag.Head) return 0;
            if (rag.UpperArms != null && rag.UpperArms.Length >= 2)
            {
                if (zone == rag.UpperArms[0]) return 1;
                if (zone == rag.UpperArms[1]) return 2;
            }
            if (rag.Forearms != null && rag.Forearms.Length >= 2)
            {
                if (zone == rag.Forearms[0]) return 3;
                if (zone == rag.Forearms[1]) return 4;
            }
            if (rag.Hands != null && rag.Hands.Length >= 2)
            {
                if (zone == rag.Hands[0]) return 5;
                if (zone == rag.Hands[1]) return 6;
            }
            if (rag.Thighs != null && rag.Thighs.Length >= 2)
            {
                if (zone == rag.Thighs[0]) return 7;
                if (zone == rag.Thighs[1]) return 8;
            }
            if (rag.Shins != null && rag.Shins.Length >= 2)
            {
                if (zone == rag.Shins[0]) return 9;
                if (zone == rag.Shins[1]) return 10;
            }
            if (rag.Feet != null && rag.Feet.Length >= 2)
            {
                if (zone == rag.Feet[0] || zone == rag.Feet[1]) return 11;
            }
            return -1;
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Hit))]
        private static class Patch_ArenaTarget_Hit_StructuralAnatomy
        {
            private static void Postfix(ArenaTarget __instance, HitZone zone, Vector3 point, Vector3 direction, float energy)
            {
                if (Instance == null) return;
                try
                {
                    Instance.OnStructuralHit(__instance, zone, point, direction, energy);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("AnatomyStructuralSystem.OnStructuralHit", ex);
                }
            }
        }
    }
}

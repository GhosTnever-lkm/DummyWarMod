using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using UnityEngine;

namespace DummyWarMod.Tactics.TerminalBallistics
{
    /// <summary>
    /// Pooled per-projectile ballistic state (zero GC via Stack recycle on Ballistics.Finish).
    /// Tracks penetration power budget, hit collider/target sets to prevent double hits,
    /// and collateral target continuation count.
    /// </summary>
    public sealed class RoundBallisticState
    {
        public bool Initialized;
        public float PenetrationPower;
        public float InitialEnergy;
        public float CurrentEnergy;
        public int CollateralTargetsHit;
        public int ObstaclePenetrations;
        public readonly HashSet<int> HitColliderIds = new HashSet<int>(24);
        public readonly HashSet<int> HitTargetIds = new HashSet<int>(6);

        // Step-local findings from AnatomyLayer RaycastNonAlloc + Vessel SphereCastNonAlloc
        public AnatomicalOrgan StepOrgans;
        public BoneFractureFlags StepBones;
        public float StepExtraCost;
        public float StepMaxImpulseMult = 1.0f;
        public TissueSpec StepStrongestBoneSpec;
        public bool StepHitBone;
        public Vector3 StepBoneNormal;
        public Vector3 StepSurfaceNormal;
        public BleedProfile StepStrongestBleed;
        public bool StepHitVessel;
        public int StepZonesCount;

        public void Reset()
        {
            Initialized = false;
            PenetrationPower = 0f;
            InitialEnergy = 0f;
            CurrentEnergy = 0f;
            CollateralTargetsHit = 0;
            ObstaclePenetrations = 0;
            HitColliderIds.Clear();
            HitTargetIds.Clear();
            ResetStep();
        }

        public void ResetStep()
        {
            StepOrgans = AnatomicalOrgan.None;
            StepBones = BoneFractureFlags.None;
            StepExtraCost = 0f;
            StepMaxImpulseMult = 1.0f;
            StepStrongestBoneSpec = default;
            StepHitBone = false;
            StepBoneNormal = Vector3.zero;
            StepSurfaceNormal = Vector3.zero;
            StepStrongestBleed = default;
            StepHitVessel = false;
            StepZonesCount = 0;
        }
    }

    /// <summary>
    /// Short-lived per-target ballistic handoff record connecting BallisticPenetrationPipeline
    /// with TacticalCombatManager.ProcessAnatomicalHit and DeathPhysicsPatches (zero GC).
    /// </summary>
    public struct BallisticHitTelemetryHandoff
    {
        public float RecordedAt;
        public int ZoneInstanceId;
        public AnatomicalOrgan TracedOrgans;
        public BoneFractureFlags TracedBones;
        public bool HasPhysicalAnatomyHits;
        public bool HitMajorVessel;
        public BleedProfile StrongestBleed;
        public float IncomingEnergy;
        public float EnergyLost;
        public float ImpulseMultiplier;
        public bool BulletStopped;
        public bool HandledImpulse;
    }

    /// <summary>
    /// Modular step-by-step (prevPos -> nextPos) ballistic penetration pipeline:
    /// 1. Physics.RaycastNonAlloc + in-place distance sort on AnatomyLayer (29) organs &amp; bones.
    /// 2. Narrow Physics.SphereCastNonAlloc (r = 0.022 m) for thickened blood vessels.
    /// 3. PenetrationPower pool + HashSet&lt;int&gt; anti-rehit guard enabling bone deflection &amp; multi-target collateral.
    /// 4. Backface-free exit point computation (analytical OBB/Sphere/Capsule + frontface reverse cast for MeshCollider).
    /// 5. Feeds LocalFlinchController (energy-lost impulse + bounded live flinch) &amp; WallBloodDecalPool (1.5..3.0 m).
    /// </summary>
    public static class BallisticPenetrationPipeline
    {
        private static readonly ConditionalWeakTable<object, RoundBallisticState> activeStates = new ConditionalWeakTable<object, RoundBallisticState>();
        private static readonly Stack<RoundBallisticState> statePool = new Stack<RoundBallisticState>(64);

        private static readonly RaycastHit[] anatomyRayBuf = new RaycastHit[32];
        private static readonly RaycastHit[] vesselSphereBuf = new RaycastHit[16];
        private static readonly int[] sortOrderBuf = new int[48];
        private static readonly float[] sortDistBuf = new float[48];
        private static readonly AnatomyZoneCollider[] sortZoneBuf = new AnatomyZoneCollider[48];
        private static readonly Vector3[] sortNormalBuf = new Vector3[48];

        private static readonly Dictionary<int, BallisticHitTelemetryHandoff> targetHandoffs = new Dictionary<int, BallisticHitTelemetryHandoff>(128);
        private static readonly List<int> pruneScratch = new List<int>(32);
        private static int lastArmorStoppedTargetId;
        private static int lastArmorStoppedFrame = -1;

        public static bool IsActive => ModConfig.EnablePhysicalAnatomyBallistics != null
            && ModConfig.EnablePhysicalAnatomyBallistics.Value
            && ModConfig.EnableBallisticsOverhaul.Value;

        public static void NotifyArmorStopped(ArenaTarget target)
        {
            if (target == null) return;
            lastArmorStoppedTargetId = target.GetInstanceID();
            lastArmorStoppedFrame = Time.frameCount;
        }

        private static bool WasArmorStoppedThisFrame(ArenaTarget target)
        {
            return target != null
                && lastArmorStoppedFrame == Time.frameCount
                && lastArmorStoppedTargetId == target.GetInstanceID();
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool IsFinite(Vector3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

        public static void ResetSceneState()
        {
            targetHandoffs.Clear();
            pruneScratch.Clear();
            lastArmorStoppedTargetId = 0;
            lastArmorStoppedFrame = -1;
            AnatomyHitboxRig.ResetActiveCount();
        }

        public static RoundBallisticState GetOrCreateState(object round, float massKg, float speedMps, bool isFragment, bool isPellet)
        {
            if (round == null) return null;
            if (!activeStates.TryGetValue(round, out RoundBallisticState st))
            {
                st = statePool.Count > 0 ? statePool.Pop() : new RoundBallisticState();
                st.Reset();
                activeStates.Add(round, st);
            }
            if (!st.Initialized)
            {
                st.Initialized = true;
                st.PenetrationPower = RoundSpecs.TissuePower(round, massKg, speedMps, isFragment, isPellet);
                float initE = (IsFinite(massKg) && IsFinite(speedMps)) ? Ballistics.EnergyOf(massKg, speedMps) : 0.05f;
                st.InitialEnergy = IsFinite(initE) ? Mathf.Max(0.05f, initE) : 0.05f;
                st.CurrentEnergy = st.InitialEnergy;
            }
            return st;
        }

        public static void ReleaseRoundState(object round)
        {
            if (round == null) return;
            if (activeStates.TryGetValue(round, out RoundBallisticState st))
            {
                activeStates.Remove(round);
                st.Reset();
                if (statePool.Count < 128) statePool.Push(st);
            }
        }

        public static bool TryConsumeTargetHandoff(int targetId, int zoneId, out BallisticHitTelemetryHandoff handoff)
        {
            if (targetHandoffs.TryGetValue(targetId, out handoff)
                && (Time.time - handoff.RecordedAt) <= 0.12f
                && (zoneId == 0 || handoff.ZoneInstanceId == zoneId))
            {
                return true;
            }
            handoff = default;
            return false;
        }

        public static void MarkImpulseHandled(int targetId)
        {
            if (targetHandoffs.TryGetValue(targetId, out var h))
            {
                h.HandledImpulse = true;
                targetHandoffs[targetId] = h;
            }
        }

        /// <summary>
        /// Runs BEFORE vanilla Ballistics.Segment(r, prevPos, nextPos, ref velocity):
        /// - Performs prevPos -> nextPos RaycastNonAlloc + narrow vessel SphereCastNonAlloc on AnatomyLayer (29)
        ///   sorted by distance, respecting HitColliderIds anti-rehit set.
        /// - If this round already penetrated a target on a prior collateral step and prevPos would immediately
        ///   re-strike another HitZone of that same body, advances prevPos cleanly past the already-hit body.
        /// </summary>
        public static void OnSegmentBeforeVanilla(object round, ref Vector3 prevPos, Vector3 nextPos, Vector3 velocity, out Vector3 bodyEntryPoint)
        {
            bodyEntryPoint = prevPos;
            if (!IsActive || round == null) return;

            bool useFast = TacticalReflectionCache.RoundRefsReady;
            if (!useFast && (TacticalReflectionCache.fiRoundMass == null || TacticalReflectionCache.fiRoundFrag == null)) return;

            float mass = useFast ? TacticalReflectionCache.RoundMassRef(round) : (float)TacticalReflectionCache.fiRoundMass.GetValue(round);
            bool frag = useFast ? TacticalReflectionCache.RoundFragRef(round) : (bool)TacticalReflectionCache.fiRoundFrag.GetValue(round);
            bool pellet = TacticalReflectionCache.RoundPelletRef != null && TacticalReflectionCache.RoundPelletRef(round);
            float speed = velocity.magnitude;

            RoundBallisticState st = GetOrCreateState(round, mass, speed, frag, pellet);
            if (st == null) return;
            st.ResetStep();

            Vector3 seg = nextPos - prevPos;
            if (!IsFinite(prevPos) || !IsFinite(nextPos) || !IsFinite(velocity)) return;
            float dist = seg.magnitude;
            if (!IsFinite(dist) || dist < 1e-4f) return;
            Vector3 dir = seg / dist;

            // Two-phase fast gate: 1 cheap Raycast against RagdollBody layer (8) skips 95%+ mid-air bullet steps!
            // Also cleanly advances past already-pierced bodies during collateral continuation.
            RaycastHit bodyProbe = default;
            bool hitBodyLayer = false;
            int skipChecks = 0;
            while (skipChecks < 4 && dist > 0.04f)
            {
                if (!Physics.Raycast(prevPos, dir, out bodyProbe, dist, 1 << 8, QueryTriggerInteraction.Ignore))
                {
                    hitBodyLayer = false;
                    break;
                }
                HitZone hz = ShotQuery.ZoneOf(bodyProbe.collider);
                if (hz == null || hz.Owner == null)
                {
                    hitBodyLayer = false;
                    break;
                }
                int bodyId = hz.Owner.GetInstanceID();
                bool alreadyHit = st.HitTargetIds.Contains(bodyId) || st.HitColliderIds.Contains(bodyProbe.collider.GetInstanceID());
                if (!alreadyHit)
                {
                    hitBodyLayer = true;
                    break;
                }

                // Collateral round still touching sibling HitZone of already-pierced target -> advance past it
                ComputeBackfaceFreeExitPoint(hz, bodyProbe.point, dir, out Vector3 clearPt, out _, out _);
                Vector3 newStart = clearPt + dir * 0.03f;
                float adv = Vector3.Dot(newStart - prevPos, dir);
                if (adv <= 0.01f || adv >= dist)
                {
                    hitBodyLayer = false;
                    break;
                }
                prevPos = newStart;
                dist = (nextPos - prevPos).magnitude;
                skipChecks++;
            }

            if (!hitBodyLayer) return;
            bodyEntryPoint = bodyProbe.point;
            st.StepSurfaceNormal = bodyProbe.normal;

            // Focused short cast (<= 0.68 m) strictly through the struck body segment — 25x faster & more accurate than full-step SphereCast!
            Vector3 castStart = bodyProbe.point - dir * 0.04f;
            float castLen = Mathf.Min(0.68f, Mathf.Max(0.28f, dist - bodyProbe.distance + 0.35f));

            // Step 1: Physics.RaycastNonAlloc on AnatomyLayer (29) for organs & skeletal bones
            int rayCount = Physics.RaycastNonAlloc(castStart, dir, anatomyRayBuf, castLen, AnatomyZoneCollider.AnatomyLayerMask, QueryTriggerInteraction.Collide);

            // Step 2: Narrow Physics.SphereCastNonAlloc (r = 0.022 m) specifically for blood vessels
            int sphereCount = Physics.SphereCastNonAlloc(castStart, BallisticPenetrationModel.VesselSphereCastRadiusM, dir, vesselSphereBuf, castLen, AnatomyZoneCollider.AnatomyLayerMask, QueryTriggerInteraction.Collide);

            int total = 0;
            for (int i = 0; i < rayCount && total < sortZoneBuf.Length; i++)
            {
                RaycastHit h = anatomyRayBuf[i];
                if (h.collider == null) continue;
                int cid = h.collider.GetInstanceID();
                if (st.HitColliderIds.Contains(cid)) continue;
                if (!AnatomyZoneCollider.TryGet(h.collider, out AnatomyZoneCollider az)) continue;
                if (az.ParentHitZone != null && az.ParentHitZone.Owner != null && st.HitTargetIds.Contains(az.ParentHitZone.Owner.GetInstanceID()))
                    continue;

                sortOrderBuf[total] = total;
                sortDistBuf[total] = h.distance;
                sortZoneBuf[total] = az;
                sortNormalBuf[total] = h.normal;
                total++;
            }

            for (int i = 0; i < sphereCount && total < sortZoneBuf.Length; i++)
            {
                RaycastHit h = vesselSphereBuf[i];
                if (h.collider == null) continue;
                int cid = h.collider.GetInstanceID();
                if (st.HitColliderIds.Contains(cid)) continue;
                if (!AnatomyZoneCollider.TryGet(h.collider, out AnatomyZoneCollider az) || !az.IsVessel) continue;
                if (az.ParentHitZone != null && az.ParentHitZone.Owner != null && st.HitTargetIds.Contains(az.ParentHitZone.Owner.GetInstanceID()))
                    continue;

                // Deduplicate against ray hits already collected in this step
                bool dup = false;
                for (int j = 0; j < total; j++)
                {
                    if (sortZoneBuf[j] == az) { dup = true; break; }
                }
                if (dup) continue;

                sortOrderBuf[total] = total;
                sortDistBuf[total] = h.distance;
                sortZoneBuf[total] = az;
                sortNormalBuf[total] = h.normal;
                total++;
            }

            if (total == 0) return;

            // Zero-GC in-place insertion sort by hit distance
            for (int i = 1; i < total; i++)
            {
                int key = sortOrderBuf[i];
                float keyD = sortDistBuf[key];
                int j = i - 1;
                while (j >= 0 && sortDistBuf[sortOrderBuf[j]] > keyD)
                {
                    sortOrderBuf[j + 1] = sortOrderBuf[j];
                    j--;
                }
                sortOrderBuf[j + 1] = key;
            }

            // Record hits belonging to the FIRST anatomical body encountered on this segment!
            RagdollBody firstBody = null;
            for (int i = 0; i < total; i++)
            {
                int idx = sortOrderBuf[i];
                AnatomyZoneCollider az = sortZoneBuf[idx];
                if (az == null || az.ParentHitZone == null || az.ParentHitZone.Owner == null) continue;

                if (firstBody == null) firstBody = az.ParentHitZone.Owner;
                else if (az.ParentHitZone.Owner != firstBody) break; // Second body will be processed after exit (collateral!)

                st.StepZonesCount++;
                st.StepOrgans |= az.OrganFlag;
                st.StepBones |= az.BoneFlag;
                st.StepExtraCost += az.Spec.PenetrationCost * 0.42f;
                if (az.Spec.ImpulseMultiplier > st.StepMaxImpulseMult)
                    st.StepMaxImpulseMult = az.Spec.ImpulseMultiplier;
                st.StepStrongestBleed = BleedProfile.PickStronger(in st.StepStrongestBleed, in az.Spec.Bleed);

                if (az.IsVessel)
                {
                    st.StepHitVessel = true;
                }
                if (az.Spec.BoneDeflectionMaxDeg > 0.5f
                    && (!st.StepHitBone || az.Spec.BoneDeflectionMaxDeg > st.StepStrongestBoneSpec.BoneDeflectionMaxDeg))
                {
                    st.StepHitBone = true;
                    st.StepStrongestBoneSpec = az.Spec;
                    st.StepBoneNormal = sortNormalBuf[idx];
                }

                if (az.TriggerCollider != null)
                {
                    st.HitColliderIds.Add(az.TriggerCollider.GetInstanceID());
                }
            }

            // Pre-publish physical anatomy hit handoff BEFORE vanilla Strike -> ArenaTarget.Hit runs!
            if (firstBody != null && st.StepZonesCount > 0)
            {
                ArenaTarget tgt = firstBody.GetComponent<ArenaTarget>();
                if (tgt != null)
                {
                    PruneHandoffsIfNeeded();
                    targetHandoffs[tgt.GetInstanceID()] = new BallisticHitTelemetryHandoff
                    {
                        RecordedAt = Time.time,
                        ZoneInstanceId = 0,
                        TracedOrgans = st.StepOrgans,
                        TracedBones = st.StepBones,
                        HasPhysicalAnatomyHits = true,
                        HitMajorVessel = st.StepHitVessel,
                        StrongestBleed = st.StepStrongestBleed,
                        IncomingEnergy = st.CurrentEnergy,
                        EnergyLost = st.CurrentEnergy,
                        ImpulseMultiplier = st.StepMaxImpulseMult,
                        BulletStopped = true,
                        HandledImpulse = false
                    };
                }
            }
        }

        /// <summary>
        /// Runs AFTER vanilla Ballistics.Segment whenever a new HitZone was struck (regardless of whether
        /// vanilla marked Done=true or left Done=false on a high-speed pass-through):
        /// - Evaluates penetrationPower consumption from pre-impact velocity, bone deflection, EnergyLost vs RemainingPower.
        /// - Fires LocalFlinchController (AddForceAtPosition proportional to EnergyLost + bounded live flinch).
        /// - If bullet exits with remaining power: computes backface-free exit point, spawns 1.5..3.0 m
        ///   pooled wall blood decal, records hit colliders/target in HashSet&lt;int&gt;, and continues the
        ///   round's flight so it can strike a 2nd/3rd target (collateral)!
        /// - If bullet stops: sets Round.Done = true and delivers 100% kinetic impulse.
        /// </summary>
        public static bool OnSegmentAfterBodyHit(
            object round,
            Vector3 prevPos,
            Vector3 nextPos,
            Vector3 preVelocity,
            Vector3 bodyEntryPoint,
            HitZone zone,
            ref Vector3 velocity)
        {
            if (!IsActive || round == null || zone == null || zone.Owner == null) return false;
            bool useFast = TacticalReflectionCache.RoundRefsReady;
            if (!useFast && (TacticalReflectionCache.fiRoundDone == null || TacticalReflectionCache.fiRoundLast == null)) return false;

            float mass = useFast ? TacticalReflectionCache.RoundMassRef(round) : (float)TacticalReflectionCache.fiRoundMass.GetValue(round);
            bool frag = useFast ? TacticalReflectionCache.RoundFragRef(round) : (bool)TacticalReflectionCache.fiRoundFrag.GetValue(round);
            bool pellet = TacticalReflectionCache.RoundPelletRef != null && TacticalReflectionCache.RoundPelletRef(round);
            if (!IsFinite(prevPos) || !IsFinite(nextPos) || !IsFinite(preVelocity) || !IsFinite(velocity)) return false;
            float speed = preVelocity.magnitude;
            if (!IsFinite(speed) || speed < 40f) speed = velocity.magnitude;
            if (!IsFinite(speed) || speed < 40f) return false;

            RoundBallisticState st = GetOrCreateState(round, mass, speed, frag, pellet);
            if (st == null) return false;

            Vector3 dir = preVelocity.sqrMagnitude > 1f ? preVelocity.normalized : (velocity / Mathf.Max(1f, velocity.magnitude));
            Vector3 hitPos = (bodyEntryPoint - prevPos).sqrMagnitude > 1e-4f
                ? bodyEntryPoint
                : (useFast ? TacticalReflectionCache.RoundPosRef(round) : (Vector3)TacticalReflectionCache.fiRoundPos.GetValue(round));
            ArenaTarget target = zone.Owner.GetComponent<ArenaTarget>();
            AnatomicalRegion region = BodyDeformationSystem.MapRegion(zone.Region);

            // Prevent double-hitting the same segment collider
            if (zone.Shape != null) st.HitColliderIds.Add(zone.Shape.GetInstanceID());
            int bodyId = zone.Owner.GetInstanceID();
            st.HitTargetIds.Add(bodyId);
            AnatomyHitboxRig rig = zone.Owner.GetComponent<AnatomyHitboxRig>();
            if (rig != null) rig.CollectColliderIdsForSegment(zone, st.HitColliderIds);

            // If armor plate or helmet fully stopped the projectile in ArenaTarget.Stops,
            // dump 100% of kinetic energy into the struck segment (zero exit wound, zero wall splatter, zero collateral!)
            if (WasArmorStoppedThisFrame(target))
            {
                float stoppedEnergy = Mathf.Max(0.05f, Ballistics.EnergyOf(mass, speed));
                LocalFlinchController.ApplyImpactAndFlinch(
                    target, zone, hitPos, dir,
                    stoppedEnergy, stoppedEnergy, 1.15f, bulletStopped: true,
                    momentumNs: RoundSpecs.Of(round).Spec != null ? mass * speed : -1f);
                st.PenetrationPower = 0f;
                st.CurrentEnergy = 0f;
                velocity = Vector3.zero;
                if (useFast)
                {
                    TacticalReflectionCache.RoundDoneRef(round) = true;
                    TacticalReflectionCache.RoundPosRef(round) = hitPos;
                    TacticalReflectionCache.RoundVelRef(round) = Vector3.zero;
                }
                else
                {
                    TacticalReflectionCache.fiRoundDone.SetValue(round, true);
                    TacticalReflectionCache.fiRoundPos.SetValue(round, hitPos);
                    TacticalReflectionCache.fiRoundVel.SetValue(round, Vector3.zero);
                }
                return true;
            }

            // Combine base region tissue cost with physically intersected child organs/bones/vessels
            TissueSpec regionSpec = AnatomyTissueModel.ForRegionBase(region);
            TissueSpec evalSpec = st.StepHitBone ? st.StepStrongestBoneSpec : regionSpec;
            evalSpec.PenetrationCost = regionSpec.PenetrationCost + st.StepExtraCost;
            evalSpec.ImpulseMultiplier = Mathf.Max(regionSpec.ImpulseMultiplier, st.StepMaxImpulseMult);
            evalSpec.Bleed = BleedProfile.PickStronger(in regionSpec.Bleed, in st.StepStrongestBleed);

            // Compute backface-free chord thickness for accurate oblique penetration cost
            ComputeBackfaceFreeExitPoint(zone, hitPos, dir, out Vector3 exitPoint, out _, out float chordLen);
            float nominalThick = region == AnatomicalRegion.Chest || region == AnatomicalRegion.Pelvis ? 0.24f : 0.14f;
            float thickScale = Mathf.Clamp(chordLen / nominalThick, 0.50f, 2.2f);

            // Armor degradation and shallow-angle ricochet evaluation on chest plate / helmet
            float armorPenalty = 0f;
            // A wall or earlier hit may already have slowed this round. Never restore its initial budget.
            st.PenetrationPower = Mathf.Min(st.PenetrationPower,
                RoundSpecs.TissuePower(round, mass, speed, frag, pellet));
            float incomingEnergy = Mathf.Min(st.CurrentEnergy, Mathf.Max(0.05f, Ballistics.EnergyOf(mass, speed)));
            Vector3 hitNormal = st.StepHitBone && st.StepBoneNormal.sqrMagnitude > 1e-4f
                ? st.StepBoneNormal
                : (-dir);
            if (target != null && (region == AnatomicalRegion.Chest || region == AnatomicalRegion.Head))
            {
                bool hasPlate = TacticalReflectionCache.TargetPlateRef != null && TacticalReflectionCache.TargetPlateRef(target);
                bool hasHelmet = TacticalReflectionCache.TargetHelmetRef != null && TacticalReflectionCache.TargetHelmetRef(target);
                if (RoundSpecs.ActiveArmorRetained >= 0f)
                {
                    // ArenaTarget.Stops already resolved this very bullet against the armour: pay that loss, once.
                    armorPenalty = st.PenetrationPower * (1f - RoundSpecs.ActiveArmorRetained);
                }
                else if (RoundSpecs.Of(round).Spec == null
                    && ((region == AnatomicalRegion.Chest && hasPlate) || (region == AnatomicalRegion.Head && hasHelmet)))
                {
                    Vector3 surface = st.StepSurfaceNormal.sqrMagnitude > 1e-4f ? st.StepSurfaceNormal : -dir;
                    float cosAngle = Mathf.Clamp(Mathf.Abs(Vector3.Dot(dir, surface)), 0.05f, 1.0f);
                    float bThick = region == AnatomicalRegion.Chest ? 0.025f : 0.012f;
                    float bResist = region == AnatomicalRegion.Chest ? 8.5f : 5.5f;
                    float bHardness = region == AnatomicalRegion.Chest ? 0.88f : 0.78f;
                    BarrierPenetrationResult armorRes = BallisticPenetrationModel.EvaluateBarrierPenetrationAndRicochet(
                        incomingEnergy, speed, bThick, bResist, bHardness, cosAngle, UnityEngine.Random.value);
                    // Pay the armor loss once, in the same pool used by the tissue pass.
                    float retained = incomingEnergy > 0f ? Mathf.Clamp01(armorRes.ResidualEnergy / incomingEnergy) : 0f;
                    armorPenalty = st.PenetrationPower * (1f - retained);
                    if (armorRes.Ricocheted)
                    {
                        Vector3 ricDir = Vector3.Reflect(dir, surface).normalized;
                        if (ricDir.sqrMagnitude < 1e-4f) ricDir = dir;
                        Vector3 ricVel = ricDir * armorRes.ResidualSpeedMps;
                        st.CurrentEnergy = armorRes.ResidualEnergy;
                        st.PenetrationPower *= retained;
                        velocity = ricVel;
                        if (useFast)
                        {
                            TacticalReflectionCache.RoundDoneRef(round) = false;
                            TacticalReflectionCache.RoundPosRef(round) = hitPos + ricDir * 0.035f;
                            TacticalReflectionCache.RoundVelRef(round) = ricVel;
                            TacticalReflectionCache.RoundLastRef(round) = null;
                        }
                        else
                        {
                            TacticalReflectionCache.fiRoundDone.SetValue(round, false);
                            TacticalReflectionCache.fiRoundPos.SetValue(round, hitPos + ricDir * 0.035f);
                            TacticalReflectionCache.fiRoundVel.SetValue(round, ricVel);
                            TacticalReflectionCache.fiRoundLast.SetValue(round, null);
                        }
                        LocalFlinchController.ApplyImpactAndFlinch(
                            target, zone, hitPos, dir,
                            incomingEnergy, armorRes.EnergyLost, 0.85f, bulletStopped: false);
                        TacticalTelemetry.BoneDeflectionsRecorded++;
                        return true;
                    }
                }
            }

            PenetrationStepResult stepRes = BallisticPenetrationModel.EvaluateTissuePass(new PenetrationStepInput
            {
                RemainingPower = st.PenetrationPower,
                IncomingSpeedMps = speed,
                IncomingEnergy = incomingEnergy,
                Direction = new SimVec3(dir.x, dir.y, dir.z),
                HitNormal = new SimVec3(hitNormal.x, hitNormal.y, hitNormal.z),
                Tissue = evalSpec,
                ThicknessScale = thickScale,
                ArmorCostPenalty = armorPenalty,
                Seed01 = UnityEngine.Random.value
            });

            if (st.StepHitVessel) TacticalTelemetry.VesselHitsRecorded++;
            if (stepRes.DeflectedByBone) TacticalTelemetry.BoneDeflectionsRecorded++;

            // Apply kinetic impulse strictly proportional to EnergyLost (+ bounded live local flinch!)
            if (target != null)
            {
                PruneHandoffsIfNeeded();
                int tid = target.GetInstanceID();
                targetHandoffs[tid] = new BallisticHitTelemetryHandoff
                {
                    RecordedAt = Time.time,
                    ZoneInstanceId = zone.GetInstanceID(),
                    TracedOrgans = st.StepOrgans,
                    TracedBones = st.StepBones,
                    HasPhysicalAnatomyHits = st.StepZonesCount > 0,
                    HitMajorVessel = st.StepHitVessel,
                    StrongestBleed = evalSpec.Bleed,
                    IncomingEnergy = incomingEnergy,
                    EnergyLost = stepRes.EnergyLost,
                    ImpulseMultiplier = evalSpec.ImpulseMultiplier,
                    BulletStopped = stepRes.BulletStopped,
                    HandledImpulse = true
                };

                LocalFlinchController.ApplyImpactAndFlinch(
                    target, zone, hitPos, dir,
                    incomingEnergy, stepRes.EnergyLost, evalSpec.ImpulseMultiplier, stepRes.BulletStopped,
                    RoundSpecs.Of(round).Spec != null
                        ? BulletSpecModel.DeliveredMomentumNs(mass, speed, new SimVec3(dir.x, dir.y, dir.z), stepRes.RemainingSpeedMps, stepRes.ExitDirection)
                        : -1f);

                // Heavy-caliber (.50 BMG / .338 / 4-gauge) or concentrated bone-shattering fire can sever limbs!
                if (DismembermentModel.CanRegionDismember(region))
                {
                    BlastDismembermentPatches.TryBallisticLimbDismemberment(
                        target, zone, hitPos, dir, incomingEnergy,
                        boneShattered: st.StepHitBone || stepRes.DeflectedByBone);
                }
            }

            // Update remaining penetration power pool
            st.PenetrationPower = stepRes.RemainingPower;
            st.CurrentEnergy = stepRes.RemainingEnergy;

            bool canContinue = stepRes.BulletExited
                && st.CollateralTargetsHit < BallisticPenetrationModel.MaxCollateralTargets;

            if (!canContinue)
            {
                // Enforce round stop even if vanilla thought it passed through
                velocity = Vector3.zero;
                if (useFast)
                {
                    TacticalReflectionCache.RoundDoneRef(round) = true;
                    TacticalReflectionCache.RoundPosRef(round) = hitPos;
                    TacticalReflectionCache.RoundVelRef(round) = Vector3.zero;
                }
                else
                {
                    TacticalReflectionCache.fiRoundDone.SetValue(round, true);
                    TacticalReflectionCache.fiRoundPos.SetValue(round, hitPos);
                    TacticalReflectionCache.fiRoundVel.SetValue(round, Vector3.zero);
                }
                return true;
            }

            Vector3 outDir = new Vector3(stepRes.ExitDirection.X, stepRes.ExitDirection.Y, stepRes.ExitDirection.Z);
            if (outDir.sqrMagnitude < 1e-5f) outDir = dir;
            outDir.Normalize();

            // Straight exits already have a chord from the entry pass.
            if (stepRes.DeflectedByBone)
                ComputeBackfaceFreeExitPoint(zone, hitPos, outDir, out exitPoint, out _, out _);

            // Record 3D X-Ray bullet penetration trace beam if X-Ray inspection mode is active
            DeepAnatomyVisualSystem.Instance?.RecordXRayBulletTrace(target, hitPos, exitPoint, region);

            // Spawn airborne exit blood cone (Burst) + 1.5..3.0 m flight-delayed wall blood splatter & gravity drips
            WallBloodDecalPool.TrySpawnExitSplatter(
                zone, exitPoint, outDir, stepRes.RemainingEnergy, in evalSpec.Bleed, st.StepHitVessel, zone.Owner);

            // Continue bullet flight for collateral hit on target #2/#3 or wall behind!
            st.CollateralTargetsHit++;
            if (st.CollateralTargetsHit >= 2)
            {
                TacticalTelemetry.CollateralHitsRecorded++;
            }

            Vector3 newPos = exitPoint + outDir * 0.035f;
            Vector3 newVel = outDir * stepRes.RemainingSpeedMps;
            velocity = newVel;

            if (useFast)
            {
                TacticalReflectionCache.RoundDoneRef(round) = false;
                TacticalReflectionCache.RoundPosRef(round) = newPos;
                TacticalReflectionCache.RoundVelRef(round) = newVel;
                TacticalReflectionCache.RoundLastRef(round) = null;
            }
            else
            {
                TacticalReflectionCache.fiRoundDone.SetValue(round, false);
                TacticalReflectionCache.fiRoundPos.SetValue(round, newPos);
                TacticalReflectionCache.fiRoundVel.SetValue(round, newVel);
                TacticalReflectionCache.fiRoundLast.SetValue(round, null);
            }

            return true;
        }

        /// <summary>
        /// Backface-free exit point computation:
        /// - BoxCollider: analytical OBB ray exit (zero reliance on backfaces).
        /// - SphereCollider: analytical sphere exit.
        /// - CapsuleCollider: analytical local bounding OBB / cylinder-cap exit.
        /// - MeshCollider / arbitrary: casts reverse ray strictly from OUTSIDE toward FRONTFACE (-outDir),
        ///   falling back to analytical OBB bounds if reverse ray misses. Never relies on MeshCollider backfaces!
        /// </summary>
        public static void ComputeBackfaceFreeExitPoint(
            HitZone zone,
            Vector3 entryWorld,
            Vector3 outDirWorld,
            out Vector3 exitWorld,
            out Vector3 exitNormalWorld,
            out float chordLen)
        {
            Vector3 dir = (IsFinite(outDirWorld) && outDirWorld.sqrMagnitude > 1e-6f) ? outDirWorld.normalized : Vector3.forward;
            if (!IsFinite(entryWorld)) entryWorld = Vector3.zero;
            exitWorld = entryWorld + dir * 0.18f;
            exitNormalWorld = dir;
            chordLen = 0.18f;

            if (zone == null) return;
            Collider shape = zone.Shape;
            Transform tf = zone.transform;

            Vector3 localEntry = tf.InverseTransformPoint(entryWorld);
            Vector3 localDir = tf.InverseTransformDirection(dir);
            if (localDir.sqrMagnitude < 1e-6f) localDir = Vector3.forward;
            localDir.Normalize();

            if (shape is BoxCollider box)
            {
                if (BallisticPenetrationModel.TryComputeLocalBoxExit(
                    new SimVec3(localEntry.x, localEntry.y, localEntry.z),
                    new SimVec3(localDir.x, localDir.y, localDir.z),
                    new SimVec3(box.center.x, box.center.y, box.center.z),
                    new SimVec3(box.size.x * 0.5f, box.size.y * 0.5f, box.size.z * 0.5f),
                    out SimVec3 exL, out SimVec3 nL, out float len))
                {
                    exitWorld = tf.TransformPoint(new Vector3(exL.X, exL.Y, exL.Z));
                    exitNormalWorld = tf.TransformDirection(new Vector3(nL.X, nL.Y, nL.Z)).normalized;
                    chordLen = Vector3.Distance(entryWorld, exitWorld);
                    return;
                }
            }
            else if (shape is SphereCollider sph)
            {
                if (BallisticPenetrationModel.TryComputeLocalSphereExit(
                    new SimVec3(localEntry.x, localEntry.y, localEntry.z),
                    new SimVec3(localDir.x, localDir.y, localDir.z),
                    new SimVec3(sph.center.x, sph.center.y, sph.center.z),
                    sph.radius,
                    out SimVec3 exL, out SimVec3 nL, out float len))
                {
                    exitWorld = tf.TransformPoint(new Vector3(exL.X, exL.Y, exL.Z));
                    exitNormalWorld = tf.TransformDirection(new Vector3(nL.X, nL.Y, nL.Z)).normalized;
                    chordLen = Vector3.Distance(entryWorld, exitWorld);
                    return;
                }
            }
            else if (shape is CapsuleCollider cap)
            {
                float r = Mathf.Max(0.02f, cap.radius);
                float h = Mathf.Max(r * 2f, cap.height) * 0.5f;
                Vector3 halfExt = cap.direction == 0
                    ? new Vector3(h, r, r)
                    : (cap.direction == 2 ? new Vector3(r, r, h) : new Vector3(r, h, r));
                if (BallisticPenetrationModel.TryComputeLocalBoxExit(
                    new SimVec3(localEntry.x, localEntry.y, localEntry.z),
                    new SimVec3(localDir.x, localDir.y, localDir.z),
                    new SimVec3(cap.center.x, cap.center.y, cap.center.z),
                    new SimVec3(halfExt.x, halfExt.y, halfExt.z),
                    out SimVec3 exL, out SimVec3 nL, out float len))
                {
                    exitWorld = tf.TransformPoint(new Vector3(exL.X, exL.Y, exL.Z));
                    exitNormalWorld = tf.TransformDirection(new Vector3(nL.X, nL.Y, nL.Z)).normalized;
                    chordLen = Vector3.Distance(entryWorld, exitWorld);
                    return;
                }
            }
            else if (shape != null)
            {
                // MeshCollider / non-primitive: cast strictly from OUTSIDE against FRONTFACE (-dir)!
                float span = Mathf.Clamp(shape.bounds.size.magnitude + 0.16f, 0.30f, 1.20f);
                Vector3 farOutside = entryWorld + dir * span;
                if (shape.Raycast(new Ray(farOutside, -dir), out RaycastHit frontBackHit, span))
                {
                    exitWorld = frontBackHit.point;
                    exitNormalWorld = frontBackHit.normal.sqrMagnitude > 1e-4f ? frontBackHit.normal.normalized : dir;
                    chordLen = Mathf.Max(0.03f, Vector3.Distance(entryWorld, exitWorld));
                    return;
                }

                // Analytical OBB fallback using world bounds center/extents in local space
                Vector3 bHalf = shape.bounds.extents;
                Vector3 bCenterLocal = tf.InverseTransformPoint(shape.bounds.center);
                if (BallisticPenetrationModel.TryComputeLocalBoxExit(
                    new SimVec3(localEntry.x, localEntry.y, localEntry.z),
                    new SimVec3(localDir.x, localDir.y, localDir.z),
                    new SimVec3(bCenterLocal.x, bCenterLocal.y, bCenterLocal.z),
                    new SimVec3(bHalf.x, bHalf.y, bHalf.z),
                    out SimVec3 exL, out SimVec3 nL, out _))
                {
                    exitWorld = tf.TransformPoint(new Vector3(exL.X, exL.Y, exL.Z));
                    exitNormalWorld = tf.TransformDirection(new Vector3(nL.X, nL.Y, nL.Z)).normalized;
                    chordLen = Mathf.Max(0.03f, Vector3.Distance(entryWorld, exitWorld));
                }
            }
        }

        /// <summary>
        /// Evaluates barrier/material penetration and shallow-angle ricochet for an active projectile,
        /// updating its pooled kinetic energy, penetration budget, and flight vector.
        /// </summary>
        public static BarrierPenetrationResult EvaluateObstacleBarrier(
            object round,
            float barrierThicknessM,
            float materialResistance,
            float materialHardness01,
            Vector3 hitNormal,
            Vector3 hitPoint,
            ref Vector3 velocity)
        {
            if (!IsActive || round == null) return default;
            bool useFast = TacticalReflectionCache.RoundRefsReady;
            if (!useFast && TacticalReflectionCache.fiRoundMass == null) return default;

            float mass = useFast ? TacticalReflectionCache.RoundMassRef(round) : (float)TacticalReflectionCache.fiRoundMass.GetValue(round);
            bool frag = useFast ? TacticalReflectionCache.RoundFragRef(round) : (bool)TacticalReflectionCache.fiRoundFrag.GetValue(round);
            bool pellet = TacticalReflectionCache.RoundPelletRef != null && TacticalReflectionCache.RoundPelletRef(round);
            if (!IsFinite(velocity) || !IsFinite(hitPoint)) return default;
            float speed = velocity.magnitude;
            if (!IsFinite(speed) || speed <= 1f) return default;

            RoundBallisticState st = GetOrCreateState(round, mass, speed, frag, pellet);
            if (st == null) return default;

            Vector3 dir = velocity / speed;
            float incomingEnergy = st.CurrentEnergy > 0.05f ? st.CurrentEnergy : Mathf.Max(0.05f, Ballistics.EnergyOf(mass, speed));
            Vector3 safeNormal = (IsFinite(hitNormal) && hitNormal.sqrMagnitude > 1e-4f) ? hitNormal.normalized : -dir;
            float cosAngle = Mathf.Clamp(Mathf.Abs(Vector3.Dot(dir, safeNormal)), 0.05f, 1.0f);

            BarrierPenetrationResult res = BallisticPenetrationModel.EvaluateBarrierPenetrationAndRicochet(
                incomingEnergy, speed, barrierThicknessM, materialResistance, materialHardness01, cosAngle, UnityEngine.Random.value);

            st.CurrentEnergy = res.ResidualEnergy;
            if (res.Penetrated)
            {
                st.ObstaclePenetrations++;
                float ratio = incomingEnergy > 1e-4f ? Mathf.Clamp01(res.ResidualEnergy / incomingEnergy) : 0f;
                st.PenetrationPower = Mathf.Max(0f, st.PenetrationPower * ratio);
                velocity = dir * res.ResidualSpeedMps;
            }
            else if (res.Ricocheted)
            {
                Vector3 ricDir = Vector3.Reflect(dir, safeNormal).normalized;
                if (ricDir.sqrMagnitude < 1e-4f) ricDir = dir;
                velocity = ricDir * res.ResidualSpeedMps;
                st.PenetrationPower = Mathf.Max(0f, st.PenetrationPower * 0.45f);
                if (useFast)
                {
                    TacticalReflectionCache.RoundPosRef(round) = hitPoint + ricDir * 0.035f;
                    TacticalReflectionCache.RoundVelRef(round) = velocity;
                }
                else if (TacticalReflectionCache.fiRoundPos != null && TacticalReflectionCache.fiRoundVel != null)
                {
                    TacticalReflectionCache.fiRoundPos.SetValue(round, hitPoint + ricDir * 0.035f);
                    TacticalReflectionCache.fiRoundVel.SetValue(round, velocity);
                }
            }
            else
            {
                st.PenetrationPower = 0f;
                velocity = Vector3.zero;
            }

            return res;
        }

        private static void PruneHandoffsIfNeeded()
        {
            if (targetHandoffs.Count < 110) return;
            float cutoff = Time.time - 2.0f;
            pruneScratch.Clear();
            foreach (var kv in targetHandoffs)
            {
                if (kv.Value.RecordedAt < cutoff) pruneScratch.Add(kv.Key);
            }
            if (pruneScratch.Count > 0)
            {
                for (int i = 0; i < pruneScratch.Count; i++) targetHandoffs.Remove(pruneScratch[i]);
            }
            else
            {
                targetHandoffs.Clear();
            }
        }
    }
}

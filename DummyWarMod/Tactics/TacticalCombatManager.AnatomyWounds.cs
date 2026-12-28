using System;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics.TerminalBallistics;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.AI;

namespace DummyWarMod.Tactics
{
    public sealed partial class TacticalCombatManager
    {
        // =========================================================================
        //  UNIFIED PROCEDURAL WOUND ANIMATIONS (Femoral Artery, Gut, Chest, Arm, Helmet)
        // =========================================================================
        public void TriggerWoundAnimation(
            ArenaTarget target,
            HitZone zone,
            Vector3 worldPoint,
            Vector3 outwardNormal,
            Vector3 shotDir,
            float energy,
            bool helmetStopped)
        {
            if (!ModConfig.EnableDetailedWoundAnimations.Value) return;
            if (target == null || target.Brain == null || target.Body == null) return;
            if (PlayerSandboxController.IsProtectedPlayer(target)) return;

            RagdollBody rag = target.Body;
            bool isHead = zone != null && zone.Region == BodyRegion.Head && rag.Head != null;
            bool isChest = zone != null && zone.Region == BodyRegion.Chest && rag.Chest != null;
            bool isPelvis = zone != null && zone.Region == BodyRegion.Pelvis;
            bool isThigh = zone != null && zone.Region == BodyRegion.Thigh;
            bool isShinOrFoot = zone != null && (zone.Region == BodyRegion.Shin || zone.Region == BodyRegion.Foot);
            bool isArm = zone != null && (zone.Region == BodyRegion.UpperArm || zone.Region == BodyRegion.Forearm || zone.Region == BodyRegion.Hand);

            float headY = isHead ? rag.Head.transform.InverseTransformPoint(worldPoint).y : 0f;
            float chestY = isChest ? rag.Chest.transform.InverseTransformPoint(worldPoint).y : 0f;

            bool hitArtery = (target.LastOrgans & Organ.Artery) != 0;
            bool hitLungOrHeart = (target.LastOrgans & (Organ.LeftLung | Organ.RightLung | Organ.Heart | Organ.Liver)) != 0;
            bool hitGut = (target.LastOrgans & Organ.Gut) != 0;

            WoundAnimKind kind = WoundAnimationModel.ClassifyHit(
                isHead, headY, isChest, chestY, isPelvis, isThigh, isShinOrFoot, isArm,
                hitArtery, hitLungOrHeart, hitGut, helmetStopped, energy);

            if (kind == WoundAnimKind.None || kind == WoundAnimKind.NeckArtery)
                return; // NeckArtery is driven with full bespoke precision by TriggerNeckWound

            int side = GetLimbSide(rag, zone);

            SoldierTacticalState st = GetState(target.Brain);
            st.WoundAnim.Trigger(kind, energy, side);
            st.WoundTargetZone = zone;
            if (zone != null)
            {
                st.WoundLocalPoint = zone.transform.InverseTransformPoint(worldPoint);
                Vector3 nrm = outwardNormal.sqrMagnitude > 0.01f ? outwardNormal.normalized : (-shotDir.normalized);
                if (nrm.sqrMagnitude < 0.01f) nrm = zone.transform.forward;
                st.WoundLocalNormal = zone.transform.InverseTransformDirection(nrm).normalized;
            }

            TacticalTelemetry.WoundAnimEvents++;

            if (kind == WoundAnimKind.FemoralLegArtery)
            {
                TacticalTelemetry.FemoralWoundEvents++;
                // Drop weapon so BOTH hands grab the bleeding thigh/femoral artery!
                if (target.Armed && target.Rifle != null && !target.Brain.PlayerControlled)
                {
                    WeaponDropPickupSystem.DropWeaponToWorld(target.Brain, target.Rifle,
                        (rag.Chest != null ? rag.Chest.transform.right : Vector3.right) * 0.9f + Vector3.up * 0.35f);
                }
                if (TacticalReflectionCache.TargetBleedingRef != null && zone != null)
                {
                    WoundBleeding wb = TacticalReflectionCache.TargetBleedingRef(target);
                    if (wb != null)
                    {
                        wb.RegisterHit(zone, worldPoint, outwardNormal.sqrMagnitude > 0.01f ? outwardNormal : -shotDir, Mathf.Clamp(energy * 30f, 24f, 60f), arterial: true, venous: true);
                    }
                }
                EmitNeckBloodBurst(target, worldPoint, outwardNormal.sqrMagnitude > 0.01f ? outwardNormal : -shotDir, shotDir, initialImpact: true, pulse: 1f, pressure: 1f);
            }
            else if (kind == WoundAnimKind.ArmShoulder && !target.Brain.PlayerControlled && target.Armed && target.Rifle != null && !target.Rifle.Pistol)
            {
                // Shot in arm/shoulder -> lose grip on heavy rifle; brave bots can draw their one-handed sidearm!
                WeaponDropPickupSystem.DropWeaponToWorld(target.Brain, target.Rifle,
                    (rag.Chest != null ? rag.Chest.transform.right : Vector3.right) * 1.0f + Vector3.up * 0.3f);
                if (st.Traits.Courage >= 0.55f && target.Brain.Sidearm != null && !target.Brain.Sidearm.Empty)
                {
                    target.Brain.SwitchWeapon(1);
                }
            }
        }

        // Read-only inspection must not create tactical state or add role markers.
        public AnatomyModel InspectAnatomy(ArenaTarget target)
        {
            return target != null && target.Brain != null && states.TryGetValue(target.Brain.GetInstanceID(), out var state)
                ? state.Anatomy : null;
        }

        /// <summary>
        /// Full 20-organ anatomical bullet ray trace + localized body deformation + physiological & vocal consequences!
        /// Highlights: Thoracic/Lumbar spinal cord hits cause IMMEDIATE paraplegia/collapse WITHOUT instant death;
        /// Trachea/Carotid hits cut off speech immediately into wet throat choking/wheezing;
        /// Eyes/Jaw hits trigger blind face-covering stagger; Heart/Lungs/Liver/Spleen/Kidneys/Pelvis/Femoral each react uniquely!
        /// </summary>
        public void ProcessAnatomicalHit(ArenaTarget target, HitZone zone, Vector3 worldPoint, Vector3 outwardNormal, Vector3 shotDir, float energy, bool helmetStopped)
        {
            ProcessAnatomicalHit(target, zone, worldPoint, outwardNormal, shotDir, energy, helmetStopped, hasPrecomputedPath: false, precomputedPath: default);
        }

        public void ProcessAnatomicalHit(ArenaTarget target, HitZone zone, Vector3 worldPoint, Vector3 outwardNormal, Vector3 shotDir, float energy, bool helmetStopped, bool hasPrecomputedPath, in AnatomyPath precomputedPath)
        {
            if (target == null || target.Body == null || zone == null) return;
            if (PlayerSandboxController.IsProtectedPlayer(target)) return;
            if (float.IsNaN(worldPoint.x) || float.IsInfinity(worldPoint.x)
                || float.IsNaN(worldPoint.y) || float.IsInfinity(worldPoint.y)
                || float.IsNaN(worldPoint.z) || float.IsInfinity(worldPoint.z)) return;
            if (float.IsNaN(energy) || float.IsInfinity(energy) || energy < 0f) energy = 0f;

            RagdollBody rag = target.Body;
            bool validDir = !float.IsNaN(shotDir.x) && !float.IsInfinity(shotDir.x)
                && !float.IsNaN(shotDir.y) && !float.IsInfinity(shotDir.y)
                && !float.IsNaN(shotDir.z) && !float.IsInfinity(shotDir.z)
                && shotDir.sqrMagnitude > 1e-6f;
            Vector3 dir = validDir ? shotDir.normalized : Vector3.forward;

            // Compute exact side index for bilateral limbs (0 = Left, 1 = Right)
            int side = GetLimbSide(rag, zone);

            // Reuse precomputed path from Patch_ArenaTarget_Hit.Prefix when available (single trace per hit!)
            AnatomyPath path = default;
            if (hasPrecomputedPath)
            {
                path = precomputedPath;
            }
            else if (!helmetStopped && validDir && energy > 0f && ModConfig.EnableDeepAnatomy.Value)
            {
                BallisticPenetrationPipeline.ComputeBackfaceFreeExitPoint(zone, worldPoint, dir, out Vector3 exit, out _, out _);
                path = AnatomyTissueModel.TracePath(BodyDeformationSystem.MapRegion(zone.Region),
                    ToSim(zone.transform.InverseTransformPoint(worldPoint)),
                    ToSim(zone.transform.InverseTransformPoint(exit)), side, energy);
            }
            AnatomicalOrgan organs = path.Organs;
            BoneFractureFlags bones = path.Fractures;
            OrganHitOutcome outcome = default;
            SoldierTacticalState st = target.Brain != null ? GetState(target.Brain) : null;
            if (st != null && (path.End - path.Entry).SqrMagnitude > 0f)
            {
                outcome = st.Anatomy.ApplyPath(in path, energy);
                var snap = st.Anatomy.GetSnapshot();
                if (float.IsNaN(snap.ExtraInternalBleedRate) || float.IsInfinity(snap.ExtraInternalBleedRate))
                    snap.ExtraInternalBleedRate = 0f;
                st.LastAnatomy = snap;
            }

            // 2. Apply localized 3D mesh deformation + cumulative through-and-through perforation + bone kink!
            bool boneBroken = outcome.BoneShatteredNow || outcome.TriggerLimbBoneKink
                || (organs & (AnatomicalOrgan.FemurOrKnee | AnatomicalOrgan.ArmShoulderBone)) != 0;
            BodyDeformationSystem.Instance?.DeformAtImpact(target, zone, worldPoint, dir, energy, isBluntArmorDent: helmetStopped, boneFractured: boneBroken);

            // 2b. Deep 3D anatomical trauma cavities (skull/brain, curved ribs/organs, open compound bone shards) + clinical physiology
            if (!helmetStopped && ModConfig.EnableDeepAnatomy.Value)
            {
                Vector3 visNormal = outwardNormal.sqrMagnitude > 0.01f ? outwardNormal.normalized : -dir;
                if (zone.Region == BodyRegion.Head && energy >= 1.85f)
                {
                    DeepAnatomyVisualSystem.Instance?.ApplySkullCranialTrauma(zone, worldPoint, visNormal, energy);
                }
                else if ((zone.Region == BodyRegion.Chest || zone.Region == BodyRegion.Pelvis) && energy >= 2.2f)
                {
                    DeepAnatomyVisualSystem.Instance?.ApplyTorsoCavityTrauma(zone, worldPoint, visNormal, zone.Region == BodyRegion.Chest, energy);
                }
                else if (boneBroken && zone.Region != BodyRegion.Head && zone.Region != BodyRegion.Chest && zone.Region != BodyRegion.Pelvis)
                {
                    DeepAnatomyVisualSystem.Instance?.ApplyOpenFractureProtrusion(zone, worldPoint, visNormal);
                }

                DeepPhysiologyRuntime.Instance?.RegisterBulletTrauma(target, zone, organs, bones, energy, isRightSide: side == 1);
            }

            if (outcome.BoneShatteredNow)
            {
                TacticalTelemetry.BoneFracturesRecorded++;
                if (outcome.KneeShatteredNow) TacticalTelemetry.KneeShatterCollapses++;
                WeaponAudioManager.PlayBoneFractureSnap(worldPoint, energy);

                // Trigger native joint fracture & visual limb kink on limb HitZones!
                if (zone.Joint != null && !zone.Fractured && !zone.Lost && zone.Region != BodyRegion.Head && zone.Region != BodyRegion.Chest)
                {
                    try { target.BreakBone(zone, worldPoint, dir, Mathf.Clamp(energy * 0.45f, 0.35f, 0.75f)); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.BreakBone", ex); }
                }
            }

            if (target.Brain == null) return; // Civilian handled by CivilianAgent.OnBulletHit

            if (organs != AnatomicalOrgan.None || bones != BoneFractureFlags.None)
            {
                if (organs != AnatomicalOrgan.None) TacticalTelemetry.OrganHitsRecorded++;

                // Sync cardiovascular failure (Heart / Aorta / VenaCava) directly into vanilla heartFailsAt & heartTarget
                if (outcome.IsCriticalCardiovascular && !rag.Dead)
                {
                    if (TacticalReflectionCache.TargetHeartFailsAtRef != null && outcome.HeartFailDelaySec > 0f)
                    {
                        float targetFail = Time.time + outcome.HeartFailDelaySec;
                        float curFail = TacticalReflectionCache.TargetHeartFailsAtRef(target);
                        if (curFail < 0f || targetFail < curFail)
                            TacticalReflectionCache.TargetHeartFailsAtRef(target) = targetFail;
                    }
                    if (target.Vitals != null && TacticalReflectionCache.PhysiologyHeartTargetRef != null)
                    {
                        float curHt = TacticalReflectionCache.PhysiologyHeartTargetRef(target.Vitals);
                        TacticalReflectionCache.PhysiologyHeartTargetRef(target.Vitals) = Mathf.Min(curHt, 0.12f);
                    }
                }

                // Brain / catastrophic heart instant kill -> immediately silence any mid-sentence voice!
                if (outcome.InstantFatal)
                {
                    VoiceSoundManager.Instance?.InterruptSpeaker(target.Brain.GetInstanceID());
                    if (!rag.Dead && TacticalReflectionCache.TargetDie != null)
                    {
                        try { TacticalReflectionCache.TargetDie(target, DeathCause.Brain); }
                        catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.DieBrain", ex); }
                    }
                    return;
                }

                // Trachea / Carotid throat hit -> highest vocal priority! Check BEFORE jaw/mouth so a simultaneous hit
                // never burns MouthMuffledGroan's cooldown only to immediately interrupt it!
                if ((organs & (AnatomicalOrgan.Trachea | AnatomicalOrgan.CarotidArtery)) != 0)
                {
                    VoiceSoundManager.Instance?.InterruptSpeaker(target.Brain.GetInstanceID());
                    TriggerNeckWound(target, zone, worldPoint, outwardNormal, dir, energy);
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.ThroatChoke);
                    return;
                }

                // Jaw / Mouth shattered -> cut off clear speech immediately, visually drop lower jaw, emit muffled bloody groan!
                if (outcome.JawMouthHitNow)
                {
                    VoiceSoundManager.Instance?.InterruptSpeaker(target.Brain.GetInstanceID());
                    SoldierLook sl = st != null
                        ? (st.CachedLook != null ? st.CachedLook : (st.CachedLook = target.GetComponent<SoldierLook>()))
                        : target.GetComponent<SoldierLook>();
                    if (sl != null && sl.Mouth != null)
                    {
                        sl.MouthOpen = 0.032f;
                        sl.Mouth.localScale = new Vector3(0.044f, 0.022f, 0.012f);
                    }
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.MouthMuffledGroan);
                }

                // SPINAL CORD INJURY: drops IMMEDIATELY paralyzed, does NOT die instantly!
                if (outcome.ParalyzeLegs)
                {
                    TacticalTelemetry.SpinalParalysisEvents++;
                    if (rag.Thighs != null)
                    {
                        for (int k = 0; k < rag.Thighs.Length; k++) if (rag.Thighs[k] != null) rag.Thighs[k].Strength = 0.04f;
                    }
                    if (rag.Shins != null)
                    {
                        for (int k = 0; k < rag.Shins.Length; k++) if (rag.Shins[k] != null) rag.Shins[k].Strength = 0.04f;
                    }
                    if (outcome.ParalyzeArms && rag.UpperArms != null)
                    {
                        for (int k = 0; k < rag.UpperArms.Length; k++) if (rag.UpperArms[k] != null) rag.UpperArms[k].Strength = 0.04f;
                    }

                    if (target.Phase == ActiveRagdollPhase.Walking && TacticalReflectionCache.TargetEnterPhase != null)
                    {
                        try { TacticalReflectionCache.TargetEnterPhase(target, ActiveRagdollPhase.Collapsing); }
                        catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.EnterCollapsingSpine", ex); }
                    }
                    if (outcome.DropWeapon && target.Armed && target.Rifle != null && !target.Brain.PlayerControlled)
                    {
                        WeaponDropPickupSystem.DropWeaponToWorld(target.Brain, target.Rifle, dir * 0.7f + Vector3.up * 0.25f);
                    }

                    int variant = UnityEngine.Random.Range(0, 3);
                    st.WoundAnim.Trigger(WoundAnimKind.SpinalParalysis, energy, -1, variant);
                    st.WoundTargetZone = zone;
                    st.WoundLocalPoint = zone.transform.InverseTransformPoint(worldPoint);
                    st.WoundLocalNormal = zone.transform.InverseTransformDirection(outwardNormal.sqrMagnitude > 0.01f ? outwardNormal.normalized : -dir).normalized;
                    TacticalTelemetry.WoundAnimEvents++;

                    if (outcome.ParalyzeBreathing)
                    {
                        VoiceSoundManager.Instance?.InterruptSpeaker(target.Brain.GetInstanceID());
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.ThroatChoke);
                    }
                    else
                    {
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.SpinalShock);
                    }
                    return;
                }

                // SHATTERED KNEE / FEMUR / TIBIA / PELVIS OR ARM BONE FRACTURE:
                // Immediate collapse (for leg/knee/pelvis), drops two-handed gun if arm broken, phased scream -> clutch -> bandage!
                if (outcome.BoneShatteredNow && !outcome.JawMouthHitNow)
                {
                    bool isLegOrPelvis = zone.IsLeg || zone.Region == BodyRegion.Pelvis || outcome.KneeShatteredNow;
                    bool isArmBone = zone.Region == BodyRegion.UpperArm || zone.Region == BodyRegion.Forearm || zone.Region == BodyRegion.Hand
                        || (bones & (BoneFractureFlags.LeftShoulderClavicle | BoneFractureFlags.RightShoulderClavicle)) != 0;

                    if (isArmBone && side >= 0 && side <= 1)
                    {
                        if (rag.UpperArms != null && side < rag.UpperArms.Length && rag.UpperArms[side] != null)
                            rag.UpperArms[side].Strength = 0.05f;
                        if (rag.Forearms != null && side < rag.Forearms.Length && rag.Forearms[side] != null)
                            rag.Forearms[side].Strength = 0.05f;

                        // Right arm broken drops ANY held weapon; Left arm broken drops heavy 2-handed rifles & draws 1H sidearm!
                        if (!target.Brain.PlayerControlled && target.Armed && target.Rifle != null && (side == 1 || !target.Rifle.Pistol))
                        {
                            WeaponDropPickupSystem.DropWeaponToWorld(target.Brain, target.Rifle, dir * 0.9f + Vector3.up * 0.35f);
                            if (side == 0 && !st.Anatomy.RightArmBroken && target.Brain.Sidearm != null && !target.Brain.Sidearm.Empty)
                            {
                                target.Brain.SwitchWeapon(1);
                            }
                        }
                    }

                    if (isLegOrPelvis)
                    {
                        if (side >= 0 && side <= 1)
                        {
                            if (rag.Thighs != null && side < rag.Thighs.Length && rag.Thighs[side] != null)
                                rag.Thighs[side].Strength = Mathf.Min(rag.Thighs[side].Strength, outcome.KneeShatteredNow ? 0.06f : 0.12f);
                            if (rag.Shins != null && side < rag.Shins.Length && rag.Shins[side] != null)
                                rag.Shins[side].Strength = Mathf.Min(rag.Shins[side].Strength, outcome.KneeShatteredNow ? 0.05f : 0.10f);
                        }
                        if (target.Phase != ActiveRagdollPhase.OnGround && target.Phase != ActiveRagdollPhase.Falling && TacticalReflectionCache.TargetEnterPhase != null)
                        {
                            try { TacticalReflectionCache.TargetEnterPhase(target, ActiveRagdollPhase.Falling); }
                            catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.EnterFallingBone", ex); }
                        }
                    }

                    if (isLegOrPelvis || isArmBone)
                    {
                        st.BoneFractureZone = zone;
                        st.BoneFractureLocalPoint = zone.transform.InverseTransformPoint(worldPoint);
                        st.PoseArbiter.NotifyBoneShattered(Time.time, side >= 0 ? side : 0, isLegOrPelvis);
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.BoneShatterScream);
                        if ((organs & AnatomicalOrgan.FemoralArtery) == 0)
                        {
                            return;
                        }
                    }
                }

                // Trigger organ-specific multi-variation wound animation!
                WoundAnimKind organAnim = WoundAnimationModel.ClassifyFromOrgans(organs, helmetStopped);
                if (organAnim != WoundAnimKind.None)
                {
                    int variant = (st.InstanceId + (int)organs) % 3;
                    st.WoundAnim.Trigger(organAnim, energy, side, variant);
                    st.WoundTargetZone = zone;
                    st.WoundLocalPoint = zone.transform.InverseTransformPoint(worldPoint);
                    st.WoundLocalNormal = zone.transform.InverseTransformDirection(outwardNormal.sqrMagnitude > 0.01f ? outwardNormal.normalized : -dir).normalized;
                    TacticalTelemetry.WoundAnimEvents++;

                    if (outcome.DropWeapon && target.Armed && target.Rifle != null && !target.Brain.PlayerControlled)
                    {
                        WeaponDropPickupSystem.DropWeaponToWorld(target.Brain, target.Rifle, dir * 0.9f + Vector3.up * 0.35f);
                    }
                    if (outcome.ImmediateCollapse && target.Phase == ActiveRagdollPhase.Walking && TacticalReflectionCache.TargetEnterPhase != null)
                    {
                        try { TacticalReflectionCache.TargetEnterPhase(target, ActiveRagdollPhase.Collapsing); }
                        catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.EnterCollapsingOrgan", ex); }
                    }

                    if (organAnim == WoundAnimKind.FemoralLegArtery)
                    {
                        TacticalTelemetry.FemoralWoundEvents++;
                        EmitNeckBloodBurst(target, worldPoint, outwardNormal.sqrMagnitude > 0.01f ? outwardNormal : -dir, dir, initialImpact: true, pulse: 1f, pressure: 1f);
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.WoundAgonyGroan);
                    }
                    else if ((organs & (AnatomicalOrgan.LeftLung | AnatomicalOrgan.RightLung | AnatomicalOrgan.Diaphragm)) != 0)
                    {
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.LungWheezeCough);
                    }
                    else if ((organs & (AnatomicalOrgan.StomachGut | AnatomicalOrgan.Liver | AnatomicalOrgan.Spleen | AnatomicalOrgan.Kidneys | AnatomicalOrgan.PelvisBone)) != 0)
                    {
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, UnityEngine.Random.value < 0.55f ? VoiceCategory.WoundAgonyGroan : VoiceCategory.PainHit, 0f, WoundSeverityTier.Heavy);
                    }
                    else
                    {
                        WoundSeverityTier tier = energy >= 1.65f ? WoundSeverityTier.Heavy : (energy <= 0.75f ? WoundSeverityTier.Graze : WoundSeverityTier.Normal);
                        VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.PainHit, 0f, tier);
                    }
                    return;
                }
            }

            // Fallback to existing region-based wound animation + pain vocalization
            TriggerWoundAnimation(target, zone, worldPoint, outwardNormal, dir, energy, helmetStopped);
            if (!helmetStopped)
            {
                WoundSeverityTier fbTier = energy >= 1.85f ? WoundSeverityTier.Heavy : (energy <= 0.80f ? WoundSeverityTier.Graze : WoundSeverityTier.Normal);
                VoiceSoundManager.Instance?.TryPlaySoldierVoice(target.Brain, VoiceCategory.PainHit, 0f, fbTier);
            }
        }

        private void StepAllWoundsAndPosesFixed(float dt)
        {
            var all = CombatBrain.All;
            int count = all.Count;
            if (count == 0)
            {
                ActiveBrokenArmCount = 0;
                return;
            }

            float now = Time.time;
            bool detailedWounds = ModConfig.EnableDetailedWoundAnimations.Value;
            int brokenArmCnt = 0;

            for (int i = 0; i < count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || b.Body == null || b.Body.Body == null) continue;
                int id = b.GetInstanceID();
                if (!states.TryGetValue(id, out SoldierTacticalState st)) continue;

                ArenaTarget target = b.Body;
                RagdollBody rag = target.Body;
                bool bodyDead = rag.Dead;
                bool deadForPose = !b.Alive || bodyDead;

                bool healthyFastPath = !deadForPose && !b.PlayerControlled && b.Captive == CombatBrain.Captivity.None
                    && b.Current != CombatBrain.Mode.Aid && b.DraggedBy == null
                    && target.Phase == ActiveRagdollPhase.Walking && !target.KneelingHeld && !target.Prone
                    && b.Severity < 0.05f && !st.NeckWound.Active && !st.WoundAnim.Active
                    && !st.Anatomy.AnyKneeShattered && !st.Anatomy.LeftArmBroken && !st.Anatomy.RightArmBroken
                    && !st.Anatomy.LegsParalyzed && !st.Anatomy.ArmsParalyzed
                    && !st.EnemyApproachingClose && !st.EnemyAimingAtMe
                    && st.LastPose.WinningState == ExclusivePoseState.None
                    && !st.LastPose.LeftArmForceLimp && !st.LastPose.RightArmForceLimp
                    && !st.PoseArbiter.IsBoneAgonyActive(now)
                    && (target.Vitals == null || target.Vitals.Consciousness >= 0.24f);

                if (healthyFastPath)
                {
                    if (detailedWounds && st.LastWoundAnim.Active) st.LastWoundAnim = default;
                    continue;
                }

                StepPoseArbiterAndBoneShieldForSoldier(b, st, id, target, rag, deadForPose, now);
                if (st.LastPose.LeftArmForceLimp || st.LastPose.RightArmForceLimp)
                {
                    brokenArmCnt++;
                }

                bool hasNeck = st.NeckWound.Active;
                bool hasWound = detailedWounds && st.WoundAnim.Active;
                if (!hasNeck && !hasWound)
                {
                    if (detailedWounds) st.LastWoundAnim = default;
                    continue;
                }

                float heartPhase = target.Vitals != null ? target.Vitals.HeartPhase : (now * 1.8f);
                float pressure = target.Vitals != null ? target.Vitals.Pressure : 0.75f;
                float consciousness = target.Vitals != null ? target.Vitals.Consciousness : 0.85f;

                if (hasNeck)
                {
                    StepNeckWoundForSoldier(b, st, target, rag, bodyDead, dt, now, heartPhase, pressure, consciousness);
                }
                if (hasWound && !st.NeckWound.Active)
                {
                    StepWoundAnimationForSoldier(b, st, target, rag, bodyDead, dt, now, heartPhase, pressure, consciousness);
                }
                else if (detailedWounds && !st.WoundAnim.Active)
                {
                    st.LastWoundAnim = default;
                }
            }

            ActiveBrokenArmCount = brokenArmCnt;
        }

        private void StepPoseArbiterAndBoneShieldForSoldier(CombatBrain b, SoldierTacticalState st, int id, ArenaTarget target, RagdollBody rag, bool dead, float now)
        {
            bool unconscious = target.Vitals != null && target.Vitals.Consciousness < 0.24f;
            bool onGround = target.Phase == ActiveRagdollPhase.OnGround || target.Phase == ActiveRagdollPhase.Falling || target.Phase == ActiveRagdollPhase.Collapsing;
            bool kneelingOrCrippled = target.KneelingHeld || target.Prone || st.Anatomy.LeftLegOrKneeBroken || st.Anatomy.RightLegOrKneeBroken;
            bool selfAid = b.Current == CombatBrain.Mode.Aid;
            // NOTE: CombatBrain.Captured sets Orders.Dragged=true on downed captives even when nobody is dragging them!
            // Always check b.DraggedBy != null for true physical CASEVAC dragging!
            bool dragged = b.DraggedBy != null;
            bool captive = b.Captive != CombatBrain.Captivity.None;

            bool flashBlindedShield = now < st.BlindedUntil && st.BlindShieldEyes;

            var poseOut = st.PoseArbiter.Evaluate(now, new PoseArbiterInput
            {
                IsDead = dead,
                IsUnconscious = unconscious,
                IsBeingDragged = dragged,
                IsSurrenderedOrCaptive = captive,
                IsPerformingSelfAid = selfAid,
                IsOnGround = onGround,
                IsKneelingOrCrippled = kneelingOrCrippled,
                InjurySeverity = flashBlindedShield ? Mathf.Max(b.Severity, 0.48f) : b.Severity,
                LegsParalyzed = st.Anatomy.LegsParalyzed,
                ArmsParalyzed = st.Anatomy.ArmsParalyzed,
                LeftArmBroken = st.Anatomy.LeftArmBroken || (rag.UpperArms != null && rag.UpperArms.Length > 0 && rag.UpperArms[0] != null && (rag.UpperArms[0].Fractured || rag.UpperArms[0].Lost)),
                RightArmBroken = st.Anatomy.RightArmBroken || (rag.UpperArms != null && rag.UpperArms.Length > 1 && rag.UpperArms[1] != null && (rag.UpperArms[1].Fractured || rag.UpperArms[1].Lost)),
                LeftLegBroken = st.Anatomy.LeftLegOrKneeBroken || (rag.Thighs != null && rag.Thighs.Length > 0 && rag.Thighs[0] != null && rag.Thighs[0].Fractured),
                RightLegBroken = st.Anatomy.RightLegOrKneeBroken || (rag.Thighs != null && rag.Thighs.Length > 1 && rag.Thighs[1] != null && rag.Thighs[1].Fractured),
                NeckWoundActive = st.NeckWound.Active && st.LastNeck.ClutchingNeck,
                ActiveWoundKind = st.WoundAnim.Active ? st.WoundAnim.ActiveKind : WoundAnimKind.None,
                ActiveWoundAgeSec = st.WoundAnim.AgeSec,
                ActiveBoneAgony = st.PoseArbiter.IsBoneAgonyActive(now),
                BoneAgonyAgeSec = st.PoseArbiter.BoneAgonyAge(now),
                BoneAgonyLimbSide = st.PoseArbiter.BoneFractureSide,
                ActiveHitReactionMove = now < st.HitReactionUntil && st.HasHitReactionGoal,
                EnemyApproachingClose = st.EnemyApproachingClose || flashBlindedShield,
                EnemyAimingDirectlyAtMe = st.EnemyAimingAtMe,
                NearestEnemyDist = flashBlindedShield ? Mathf.Min(st.NearestThreatDist, 3.0f) : st.NearestThreatDist,
                HoldingFirearmReadyToShootBack = !flashBlindedShield && target.Armed && target.Rifle != null && !target.Rifle.Empty && !captive,
                Archetype = st.Traits.Archetype
            });
            st.LastPose = poseOut;

            if (dead || b.PlayerControlled) return;

            // 1. Keep broken / paralyzed arms genuinely limp so they NEVER raise in surrender, cower, or clutching!
            if (poseOut.LeftArmForceLimp)
            {
                if (rag.UpperArms != null && rag.UpperArms.Length > 0 && rag.UpperArms[0] != null)
                    rag.UpperArms[0].Strength = Mathf.Min(rag.UpperArms[0].Strength, 0.05f);
                if (rag.Forearms != null && rag.Forearms.Length > 0 && rag.Forearms[0] != null)
                    rag.Forearms[0].Strength = Mathf.Min(rag.Forearms[0].Strength, 0.05f);
            }
            if (poseOut.RightArmForceLimp)
            {
                if (rag.UpperArms != null && rag.UpperArms.Length > 1 && rag.UpperArms[1] != null)
                    rag.UpperArms[1].Strength = Mathf.Min(rag.UpperArms[1].Strength, 0.05f);
                if (rag.Forearms != null && rag.Forearms.Length > 1 && rag.Forearms[1] != null)
                    rag.Forearms[1].Strength = Mathf.Min(rag.Forearms[1].Strength, 0.05f);
            }
            if (st.Anatomy.AnyKneeShattered)
            {
                bool lk = (st.Anatomy.Fractures & BoneFractureFlags.LeftKneeJoint) != 0;
                bool rk = (st.Anatomy.Fractures & BoneFractureFlags.RightKneeJoint) != 0;
                float kneeCap = st.PoseArbiter.IsBoneAgonyActive(now) ? 0.08f : 0.36f;
                if (lk && rag.Shins != null && rag.Shins.Length > 0 && rag.Shins[0] != null)
                    rag.Shins[0].Strength = Mathf.Min(rag.Shins[0].Strength, kneeCap);
                if (rk && rag.Shins != null && rag.Shins.Length > 1 && rag.Shins[1] != null)
                    rag.Shins[1].Strength = Mathf.Min(rag.Shins[1].Strength, kneeCap);
            }

            // 2. Cancel conflicting Self-Aid immediately when a higher-priority emergency/threat wins!
            if (poseOut.CancelActiveSelfAid && selfAid && TacticalReflectionCache.BrainEndAid != null)
            {
                try { TacticalReflectionCache.BrainEndAid(b); }
                catch (Exception ex) { ModDiagnostics.LogCaught("TacticalMgr.CancelSelfAid", ex); }
            }

            if (poseOut.RequestBoneScreamVoice)
            {
                VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.BoneShatterScream);
            }
            if (poseOut.RequestCowerPleadVoice && (!flashBlindedShield || st.EnemyApproachingClose || st.EnemyAimingAtMe))
            {
                VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.DefensiveCowerPlead);
            }

            // 3. Execute exclusive physical pose for BoneFractureAgony OR DefensiveHandShield!
            bool isCower = poseOut.WinningState == ExclusivePoseState.DefensiveHandShield;
            if (isCower && !st.WasDefensiveShielding)
            {
                TacticalTelemetry.DefensiveHandShieldEvents++;
            }
            st.WasDefensiveShielding = isCower;

            if (st.Lod.Tier > PhysicsLodTier.MidReduced) return;

            if (poseOut.WinningState == ExclusivePoseState.BoneFractureAgony && poseOut.BonePhase == BoneAgonyPhase.CollapseAndScream)
            {
                HitZone bz = st.BoneFractureZone != null ? st.BoneFractureZone : rag.Pelvis;
                if (bz != null && bz.Body != null && rag.Hands != null && rag.Hands.Length >= 2)
                {
                    Vector3 boneWorld = bz.transform.TransformPoint(st.BoneFractureLocalPoint);
                    float tremor = Mathf.Sin(now * 26f) * 0.018f;
                    float w = poseOut.BlendWeight01;
                    for (int s = 0; s < 2; s++)
                    {
                        bool canUse = (s == 0) ? poseOut.UseLeftArm : poseOut.UseRightArm;
                        if (!canUse) continue;
                        // If an arm itself was broken, only the OTHER healthy arm clutches the broken arm!
                        if (!st.PoseArbiter.BoneFractureIsLeg && st.PoseArbiter.BoneFractureSide == s) continue;

                        HitZone hand = rag.Hands[s];
                        if (hand == null || hand.Body == null || hand.Body.isKinematic || hand.Lost) continue;
                        float sgn = s == 0 ? -1f : 1f;
                        Vector3 desired = boneWorld + bz.transform.right * (sgn * 0.045f) + Vector3.up * (0.03f + tremor);
                        Vector3 err = desired - hand.Body.position;
                        Vector3 relVel = hand.Body.velocity - bz.Body.velocity;
                        hand.Body.AddForce(Vector3.ClampMagnitude(err * 120f - relVel * 12f, 36f) * w, ForceMode.Acceleration);
                    }
                }
            }
            else if (isCower)
            {
                // Activate native analytical 2-bone IK DriveCower when OnGround (natively checks ArmsWork(0) & ArmsWork(1)!)
                // Clear vanilla Captured Orders.Dragged flag when not actually dragged so ArenaTarget.DriveGround runs DriveCower!
                if (!dragged && target.Orders.Dragged)
                {
                    CombatOrders co = target.Orders;
                    co.Dragged = false;
                    co.StayDown = true;
                    target.Orders = co;
                }
                target.FearFrom = st.ThreatAimSourceWorld;
                target.FearUntil = now + 0.65f;

                // If kneeling / sitting / standing-crippled (not yet OnGround), shield face & chest with intact arm(s)!
                if (poseOut.ApplyKneelingHandShield && rag.Head != null && rag.Head.Body != null && rag.Hands != null && rag.Hands.Length >= 2)
                {
                    Vector3 headPos = rag.Head.Body.position;
                    Vector3 toThreat = st.ThreatAimSourceWorld - headPos;
                    if (toThreat.sqrMagnitude < 0.01f) toThreat = rag.Head.transform.forward;
                    toThreat.Normalize();
                    Vector3 right = Vector3.Cross(Vector3.up, toThreat).normalized;
                    if (right.sqrMagnitude < 0.01f) right = rag.Head.transform.right;

                    float tremor = Mathf.Sin(now * 21f + id) * 0.012f;
                    float w = poseOut.BlendWeight01;
                    for (int s = 0; s < 2; s++)
                    {
                        bool canUse = (s == 0) ? poseOut.UseLeftArm : poseOut.UseRightArm;
                        if (!canUse) continue; // Broken arm hangs limp — NEVER shields!

                        HitZone hand = rag.Hands[s];
                        if (hand == null || hand.Body == null || hand.Body.isKinematic || hand.Lost) continue;
                        float sgn = s == 0 ? -1f : 1f;
                        // Raise palms & forearms in front of face/forehead toward aiming enemy!
                        Vector3 shieldGoal = headPos + toThreat * 0.16f + right * (sgn * 0.075f) + Vector3.up * (s == 0 ? 0.05f : -0.02f) + Vector3.up * tremor;
                        Vector3 err = shieldGoal - hand.Body.position;
                        Vector3 relVel = hand.Body.velocity - rag.Head.Body.velocity;
                        hand.Body.AddForce(Vector3.ClampMagnitude(err * 115f - relVel * 11f, 34f) * w, ForceMode.Acceleration);
                    }

                    // Flinch head slightly away from gun barrel
                    rag.Head.Body.AddTorque(Vector3.up * (((id & 1) == 0 ? 1f : -1f) * 1.4f * w), ForceMode.Acceleration);
                }
            }
        }

        private void StepWoundAnimationForSoldier(CombatBrain b, SoldierTacticalState st, ArenaTarget target, RagdollBody rag, bool dead, float dt, float now, float heartPhase, float pressure, float consciousness)
        {
            var snap = st.WoundAnim.Step(dt, heartPhase, pressure, consciousness, dead);
            st.LastWoundAnim = snap;
            if (!snap.Active) return;

            if (!dead && snap.ExtraBleedMlPerSec > 0f && target.Vitals != null && !PlayerSandboxController.IsProtectedPlayer(target))
            {
                target.Vitals.Bleed(snap.ExtraBleedMlPerSec * dt);
            }

            // LOD guard: skip expensive per-hand PD forces for distant bots (> 48m)
            if (st.Lod.Tier > PhysicsLodTier.MidReduced) return;

            HitZone wz = st.WoundTargetZone;
            if (wz == null)
            {
                if (snap.Kind == WoundAnimKind.FemoralLegArtery || snap.Kind == WoundAnimKind.LegLimpStumble)
                    wz = (rag.Thighs != null && rag.Thighs.Length >= 2) ? rag.Thighs[snap.TargetSide == 0 ? 0 : 1] : rag.Pelvis;
                else if (snap.Kind == WoundAnimKind.AbdomenGut)
                    wz = rag.Pelvis;
                else if (snap.Kind == WoundAnimKind.HelmetConcussion)
                    wz = rag.Head;
                else
                    wz = rag.Chest;
            }
            if (wz == null || wz.Body == null) return;

            Vector3 woundWorld = wz.transform.TransformPoint(st.WoundLocalPoint);
            Vector3 woundNormal = wz.transform.TransformDirection(st.WoundLocalNormal).normalized;
            if (woundNormal.sqrMagnitude < 0.01f) woundNormal = wz.transform.forward;

            // Apply physical hand-clutching / spinal paralysis / blind stagger forces ONLY when PoseArbiter grants exclusive ownership!
            bool ownsPose = st.LastPose.WinningState == ExclusivePoseState.SevereOrganClutch
                || st.LastPose.WinningState == ExclusivePoseState.SpinalParalysisSprawl;
            float blendW = Mathf.Max(0.25f, st.LastPose.BlendWeight01);
            if (!dead && !b.PlayerControlled && ownsPose && rag.Hands != null && rag.Hands.Length >= 2)
            {
                if (snap.ParalyzedLegsSprawl)
                {
                    if (rag.Thighs != null)
                    {
                        for (int k = 0; k < rag.Thighs.Length; k++) if (rag.Thighs[k] != null && rag.Thighs[k].Strength > 0.05f) rag.Thighs[k].Strength = 0.04f;
                    }
                    if (rag.Shins != null)
                    {
                        for (int k = 0; k < rag.Shins.Length; k++) if (rag.Shins[k] != null && rag.Shins[k].Strength > 0.05f) rag.Shins[k].Strength = 0.04f;
                    }
                    if ((st.LastPose.UseLeftArm || st.LastPose.UseRightArm) && rag.Chest != null && rag.Chest.Body != null)
                    {
                        if (snap.Variant == 0)
                        {
                            rag.Chest.Body.AddForce(Vector3.up * 6.5f, ForceMode.Acceleration);
                        }
                        else if (snap.Variant == 2 && snap.AgeSec > 1.2f)
                        {
                            Vector3 crawlDir = -rag.Chest.transform.forward; crawlDir.y = 0f;
                            if (crawlDir.sqrMagnitude > 0.01f)
                                rag.Chest.Body.AddForce(crawlDir.normalized * 5.2f + Vector3.up * 2.5f, ForceMode.Acceleration);
                        }
                    }
                }
                else if (snap.ClutchWithBothHands)
                {
                    Vector3 sideAxis = wz.transform.right;
                    float spread = snap.Kind == WoundAnimKind.HelmetConcussion ? 0.145f
                        : (snap.Kind == WoundAnimKind.EyesFaceBlind ? 0.068f : 0.055f);
                    for (int s = 0; s < 2; s++)
                    {
                        bool armIntact = (s == 0) ? st.LastPose.UseLeftArm : st.LastPose.UseRightArm;
                        if (!armIntact) continue; // Broken arm NEVER clutches!

                        HitZone hand = rag.Hands[s];
                        if (hand == null || hand.Body == null || hand.Body.isKinematic || hand.Lost) continue;
                        float sgn = s == 0 ? -1f : 1f;
                        Vector3 desired;
                        if (snap.Kind == WoundAnimKind.HelmetConcussion && rag.Head != null && rag.Head.Body != null)
                            desired = rag.Head.Body.position + rag.Head.transform.right * (sgn * spread) + rag.Head.transform.up * 0.03f;
                        else if (snap.Kind == WoundAnimKind.EyesFaceBlind && rag.Head != null && rag.Head.Body != null)
                            desired = rag.Head.Body.position + rag.Head.transform.forward * 0.095f + rag.Head.transform.right * (sgn * spread) + rag.Head.transform.up * 0.01f;
                        else
                            desired = woundWorld + sideAxis * (sgn * spread) + woundNormal * 0.04f;
                        Vector3 err = desired - hand.Body.position;
                        Vector3 relVel = hand.Body.velocity - wz.Body.velocity;
                        hand.Body.AddForce(Vector3.ClampMagnitude(err * 135f - relVel * 12f, 40f) * blendW, ForceMode.Acceleration);
                    }
                }
                else if (snap.ClutchWithOffHand)
                {
                    int handIdx = (snap.Kind == WoundAnimKind.ArmShoulder && snap.TargetSide == 0) ? 1 : 0;
                    bool armIntact = handIdx == 0 ? st.LastPose.UseLeftArm : st.LastPose.UseRightArm;
                    if (!armIntact)
                    {
                        handIdx = 1 - handIdx;
                        armIntact = handIdx == 0 ? st.LastPose.UseLeftArm : st.LastPose.UseRightArm;
                    }
                    if (armIntact)
                    {
                        HitZone hand = rag.Hands[handIdx];
                        if (hand != null && hand.Body != null && !hand.Body.isKinematic && !hand.Lost)
                        {
                            Vector3 desired = woundWorld + woundNormal * 0.045f;
                            Vector3 err = desired - hand.Body.position;
                            Vector3 relVel = hand.Body.velocity - wz.Body.velocity;
                            hand.Body.AddForce(Vector3.ClampMagnitude(err * 110f - relVel * 11f, 34f) * blendW, ForceMode.Acceleration);
                        }
                    }
                }

                if (snap.ForceProne && !target.Prone && target.Phase == ActiveRagdollPhase.Walking)
                {
                    target.HoldKneel(false, default(Vector3));
                    target.GoProne();
                }
                else if (snap.ForceKneelOrSit && target.Phase == ActiveRagdollPhase.Walking && !target.KneelingHeld && !target.Prone)
                {
                    target.HoldKneel(true, woundWorld, ArenaTarget.KneelWork.SelfPress, -1);
                }
            }

            // Periodic organic vocalizations for sustained severe wounds (throttled cleanly by VoiceDirectorModel!)
            if (!dead && consciousness >= 0.25f && now >= st.NextWoundVoiceAt)
            {
                st.NextWoundVoiceAt = now + UnityEngine.Random.Range(4.8f, 8.2f);
                if (snap.Kind == WoundAnimKind.SpinalParalysis)
                {
                    VoiceCategory vc = st.Anatomy.BreathingParalyzed
                        ? VoiceCategory.ThroatChoke
                        : (UnityEngine.Random.value < 0.55f ? VoiceCategory.SpinalShock : VoiceCategory.MedicHelpCall);
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, vc);
                }
                else if (snap.Kind == WoundAnimKind.ChestLung)
                {
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.LungWheezeCough);
                }
                else if (snap.Kind == WoundAnimKind.FemoralLegArtery || snap.Kind == WoundAnimKind.AbdomenGut || snap.Kind == WoundAnimKind.PelvisCollapse || snap.Kind == WoundAnimKind.KidneyBackSpasm)
                {
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, UnityEngine.Random.value < 0.5f ? VoiceCategory.MedicHelpCall : VoiceCategory.WoundAgonyGroan);
                }
            }

            // Femoral leg artery pulsing bright-crimson blood spurt & drips!
            if (snap.Kind == WoundAnimKind.FemoralLegArtery)
            {
                if (snap.PulseIntensity01 > 0.24f && now >= st.WoundNextSprayAt)
                {
                    st.WoundNextSprayAt = now + 0.065f;
                    EmitNeckBloodBurst(target, woundWorld, woundNormal, woundNormal, initialImpact: false,
                        pulse: snap.PulseIntensity01, pressure: snap.Pressure01);
                }
                if (snap.Pressure01 > 0.08f && now >= st.WoundNextDripAt)
                {
                    st.WoundNextDripAt = now + (dead ? 0.26f : 0.12f);
                    EmitNeckBloodDrip(target, woundWorld, woundNormal, snap.Pressure01);
                }
            }
            else if ((snap.Kind == WoundAnimKind.ChestLung || snap.Kind == WoundAnimKind.AbdomenGut)
                && !dead && snap.Pressure01 > 0.15f && now >= st.WoundNextDripAt)
            {
                st.WoundNextDripAt = now + 0.28f;
                EmitNeckBloodDrip(target, woundWorld, woundNormal, snap.Pressure01 * 0.65f);
            }
        }

        // =========================================================================
        //  TACTICAL HIT REACTIONS & SMART ANTI-OPEN-FIELD BANDAGING
        // =========================================================================
        public void TriggerHitReaction(CombatBrain b, ArenaTarget target, HitZone zone, float energy, Vector3 shotDir)
        {
            if (!ModConfig.EnableHitReactionsAndSmartBandage.Value) return;
            if (b == null || !b.Alive || b.PlayerControlled || b.Captive != CombatBrain.Captivity.None) return;

            SoldierTacticalState st = GetState(b);
            Vector3 pos = SafePos(b);
            CoverPoint cp = GetVanillaCover(b);
            bool inCover = cp != null && (cp.Position - pos).sqrMagnitude < 2.6f * 2.6f;

            int nearbyAllies = 0;
            SoldierGrid.QueryRadius(pos.x, pos.z, 22f, queryScratch);
            for (int i = 0; i < queryScratch.Count; i++)
            {
                CombatBrain o = queryScratch[i];
                if (o != null && o != b && o.Alive && o.Team == b.Team && o.Captive == CombatBrain.Captivity.None)
                    nearbyAllies++;
            }

            bool isArterial = st.NeckWound.Active || st.WoundAnim.ActiveKind == WoundAnimKind.FemoralLegArtery;
            bool isLeg = zone != null && (zone.Region == BodyRegion.Thigh || zone.Region == BodyRegion.Shin || zone.Region == BodyRegion.Foot);
            bool isArm = zone != null && (zone.Region == BodyRegion.UpperArm || zone.Region == BodyRegion.Forearm || zone.Region == BodyRegion.Hand);
            bool isTorso = zone != null && (zone.Region == BodyRegion.Chest || zone.Region == BodyRegion.Pelvis);

            var react = BotPersonalityModel.EvaluateHitReaction(in st.Traits, new HitReactionInput
            {
                InjurySeverity = b.Severity,
                HitEnergy = energy,
                IsArterialOrNeck = isArterial,
                IsLegHit = isLeg,
                IsArmHit = isArm,
                IsGutOrChestHit = isTorso,
                InCover = inCover,
                UnderFire = b.Suppression > 0.12f || Time.time - target.LastAttackTime < 4.0f,
                EnemyVisible = b.EnemyVisible,
                NearestEnemyDist = b.Enemy != null ? Vector3.Distance(pos, PerceivedEnemyPos(b)) : 45f,
                NearbyAllies = nearbyAllies,
                Morale = st.Morale.Morale,
                Suppression = Mathf.Max(b.Suppression, st.LastSuppression.Level),
                WitnessedPowExecution = st.Memory.WitnessedPowExecution,
                Rng01 = UnityEngine.Random.value
            });

            st.ActiveHitReaction = react.Kind;
            st.HitReactionUntil = Time.time + react.DurationSec;
            st.CurrentEmotion = react.Emotion;
            st.HasHitReactionGoal = false;
            TacticalTelemetry.HitReactionEvents++;

            // Never suddenly throw hands up mid-gunfight on a bullet hit (causes unfair "killed POW" flags & overly frequent surrenders!):
            // convert DesperateSurrender hit reaction into taking cover / diving prone instead!
            if (react.Kind == HitReactionKind.DesperateSurrender)
            {
                react.Kind = HitReactionKind.DiveProneAndCrawl;
                st.ActiveHitReaction = react.Kind;
            }

            if (react.DropWeapon && target.Armed && target.Rifle != null && !target.Rifle.Pistol)
            {
                WeaponDropPickupSystem.DropWeaponToWorld(b, target.Rifle, shotDir.normalized * 1.2f + Vector3.up * 0.4f);
            }

            if (react.Kind == HitReactionKind.SprintToCover || react.Kind == HitReactionKind.DiveProneAndCrawl || react.Kind == HitReactionKind.PanicFlee)
            {
                // Find nearest cover point or escape vector away from incoming bullet!
                Vector3 threatPos = b.Enemy != null ? PerceivedEnemyPos(b) : (pos - shotDir.normalized * 25f);
                CoverPoint bestCover = FindNearestSafeCover(b, pos, threatPos, 28f);
                if (bestCover != null)
                {
                    st.HitReactionGoal = bestCover.Position;
                    st.HasHitReactionGoal = true;
                }
                else
                {
                    Vector3 away = pos - threatPos; away.y = 0f;
                    if (away.sqrMagnitude < 0.01f) away = -b.transform.forward;
                    away.Normalize();
                    Vector3 lateral = Vector3.Cross(Vector3.up, away) * (((st.InstanceId & 1) == 0) ? 0.55f : -0.55f);
                    Vector3 escapeProbe = pos + (away + lateral).normalized * 12f;
                    if (NavMesh.SamplePosition(escapeProbe, out NavMeshHit hit, 6f, -1))
                    {
                        st.HitReactionGoal = hit.position;
                        st.HasHitReactionGoal = true;
                    }
                }

                if (react.Kind == HitReactionKind.DiveProneAndCrawl && target.Phase == ActiveRagdollPhase.Walking && target.ProneRoom())
                {
                    target.GoProne();
                }
            }

            if (react.ShoutReaction && UnityEngine.Random.value < 0.24f)
            {
                BattleDirector.Report($"{b.name} [{BotPersonalityModel.ArchetypeNameRu(st.Traits.Archetype)}] {react.ReactionRu}", b.Team);
            }
        }

        private CoverPoint FindNearestSafeCover(CombatBrain b, Vector3 pos, Vector3 threatPos, float radius)
        {
            CoverGrid.QueryRadius(pos.x, pos.z, radius, coverScratch);
            CoverPoint best = null;
            float bestScore = float.MaxValue;
            Vector3 toThreat = threatPos - pos; toThreat.y = 0f;
            if (toThreat.sqrMagnitude > 0.01f) toThreat.Normalize();

            for (int i = 0; i < coverScratch.Count; i++)
            {
                CoverPoint c = coverScratch[i];
                if (c == null) continue;
                if (c.Occupant != null && c.Occupant != b) continue;
                Vector3 d = c.Position - pos; d.y = 0f;
                float dist = d.magnitude;
                if (dist > radius || dist < 0.8f) continue;
                float towardThreat = dist > 0.1f ? Vector3.Dot(d / dist, toThreat) : 0f;
                float score = dist + Mathf.Max(0f, towardThreat) * 14f - (c.Protects(threatPos) ? 9f : 0f);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = c;
                }
            }
            return best;
        }

        // =========================================================================
        //  NECK WOUND SYSTEM: TWO-HANDED THROAT GRABBING + PULSING ARTERIAL BLOOD
        // =========================================================================
        public void TriggerNeckWound(ArenaTarget target, HitZone zone, Vector3 worldPoint, Vector3 outwardNormal, Vector3 shotDir, float energy)
        {
            if (target == null || target.Brain == null || target.Body == null || target.Body.Chest == null) return;
            if (PlayerSandboxController.IsProtectedPlayer(target)) return;

            SoldierTacticalState st = GetState(target.Brain);
            bool alreadyActive = st.NeckWound.Active;
            st.NeckWound.Inflict(energy);

            Transform chestTf = target.Body.Chest.transform;
            Vector3 localPt = chestTf.InverseTransformPoint(worldPoint);
            // Clamp cleanly onto the throat/neck collar area so hands & blood align naturally on the neck
            localPt.x = Mathf.Clamp(localPt.x, -0.07f, 0.07f);
            localPt.y = Mathf.Clamp(localPt.y, 0.18f, 0.255f);
            localPt.z = Mathf.Clamp(localPt.z, -0.055f, 0.075f);
            st.NeckLocalPoint = localPt;

            Vector3 nrm = outwardNormal.sqrMagnitude > 0.01f ? outwardNormal.normalized : (-shotDir.normalized);
            if (nrm.sqrMagnitude < 0.01f) nrm = chestTf.forward;
            st.NeckLocalNormal = chestTf.InverseTransformDirection(nrm).normalized;

            // Drop weapon immediately so BOTH hands are free to desperately clutch the neck!
            if (target.Armed && target.Rifle != null)
            {
                WeaponDropPickupSystem.DropWeaponToWorld(target.Brain, target.Rifle, chestTf.right * 1.1f + Vector3.up * 0.45f, autoSwitchNext: false);
            }

            // Register heavy arterial wound on Chest/Neck for native decals & bleeding pool
            if (TacticalReflectionCache.TargetBleedingRef != null)
            {
                WoundBleeding wb = TacticalReflectionCache.TargetBleedingRef(target);
                if (wb != null)
                {
                    wb.RegisterHit(target.Body.Chest, chestTf.TransformPoint(localPt), nrm, Mathf.Clamp(energy * 32f, 22f, 65f), arterial: true, venous: true);
                }
            }

            // Immediate vivid arterial blood burst & fine mist puff
            EmitNeckBloodBurst(target, chestTf.TransformPoint(localPt), nrm, shotDir, initialImpact: true, pulse: 1f, pressure: 1f);

            if (!alreadyActive)
            {
                TacticalTelemetry.NeckWoundEvents++;
                st.Morale.OnWounded(0.85f);
                st.Suppression.AddCombatShock(0.75f);
            }
        }

        private void StepNeckWoundForSoldier(CombatBrain b, SoldierTacticalState st, ArenaTarget target, RagdollBody rag, bool dead, float dt, float now, float heartPhase, float pressure, float consciousness)
        {
            if (rag.Chest == null || rag.Chest.Body == null) return;

            st.LastNeck = st.NeckWound.Step(dt, heartPhase, pressure, consciousness, dead);

            // Stop tracking post-mortem once pressure completely drops out
            if (dead && st.LastNeck.AgeSec > 10f)
            {
                st.NeckWound.Reset();
                return;
            }

            // Drain carotid blood loss into physiology
            if (!dead && target.Vitals != null && !PlayerSandboxController.IsProtectedPlayer(target))
            {
                target.Vitals.Bleed(st.LastNeck.BleedMlPerSec * dt);
            }

            Transform chestTf = rag.Chest.transform;
            Vector3 neckWorld = chestTf.TransformPoint(st.NeckLocalPoint);
            Vector3 neckNormal = chestTf.TransformDirection(st.NeckLocalNormal).normalized;
            if (neckNormal.sqrMagnitude < 0.01f) neckNormal = chestTf.forward;
            Vector3 chestRight = chestTf.right;

            // Physical throat clutching ONLY with intact, non-broken arms under exclusive NeckArteryClutch state!
            if (st.LastNeck.ClutchingNeck && !b.PlayerControlled && st.LastPose.WinningState == ExclusivePoseState.NeckArteryClutch)
            {
                if (target.Armed && target.Rifle != null)
                {
                    WeaponDropPickupSystem.DropWeaponToWorld(b, target.Rifle, chestRight * 0.9f + Vector3.up * 0.3f, autoSwitchNext: false);
                }

                if (rag.Hands != null && rag.Hands.Length >= 2)
                {
                    for (int side = 0; side < 2; side++)
                    {
                        bool armIntact = side == 0 ? st.LastPose.UseLeftArm : st.LastPose.UseRightArm;
                        if (!armIntact) continue;

                        HitZone hand = rag.Hands[side];
                        if (hand == null || hand.Body == null || hand.Body.isKinematic || hand.Lost) continue;
                        float sgn = side == 0 ? -1f : 1f;
                        Vector3 desired = neckWorld + chestRight * (sgn * 0.052f) + neckNormal * 0.042f - chestTf.up * 0.015f;
                        Vector3 err = desired - hand.Body.position;
                        Vector3 relVel = hand.Body.velocity - rag.Chest.Body.velocity;
                        Vector3 force = Vector3.ClampMagnitude(err * 155f - relVel * 14f, 45f);
                        hand.Body.AddForce(force, ForceMode.Acceleration);
                    }
                }

                if (rag.Forearms != null && rag.Forearms.Length >= 2)
                {
                    for (int side = 0; side < 2; side++)
                    {
                        bool armIntact = side == 0 ? st.LastPose.UseLeftArm : st.LastPose.UseRightArm;
                        if (!armIntact) continue;

                        HitZone fa = rag.Forearms[side];
                        if (fa == null || fa.Body == null || fa.Body.isKinematic || fa.Lost) continue;
                        float sgn = side == 0 ? -1f : 1f;
                        Vector3 desiredElbow = neckWorld + chestRight * (sgn * 0.16f) + neckNormal * 0.12f - chestTf.up * 0.14f;
                        Vector3 err = desiredElbow - fa.Body.position;
                        Vector3 relVel = fa.Body.velocity - rag.Chest.Body.velocity;
                        fa.Body.AddForce(Vector3.ClampMagnitude(err * 55f - relVel * 8f, 22f), ForceMode.Acceleration);
                    }
                }

                if (st.LastNeck.CollapsedToKnees && target.Phase == ActiveRagdollPhase.Walking && !target.KneelingHeld)
                {
                    target.HoldKneel(true, neckWorld, ArenaTarget.KneelWork.SelfPress, -1);
                }

                // Periodic ragged throat choking / wheezing / gasping while clutching neck!
                if (now >= st.NextWoundVoiceAt)
                {
                    st.NextWoundVoiceAt = now + UnityEngine.Random.Range(3.6f, 5.8f);
                    VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.ThroatChoke);
                }
            }

            // Pulsing systolic arterial blood spray through fingers + continuous dripping down chest!
            if (st.LastNeck.PulseIntensity01 > 0.22f && now >= st.NeckNextSprayAt)
            {
                st.NeckNextSprayAt = now + 0.055f;
                EmitNeckBloodBurst(target, neckWorld, neckNormal, neckNormal, initialImpact: false,
                    pulse: st.LastNeck.PulseIntensity01, pressure: st.LastNeck.Pressure01);
            }
            if (st.LastNeck.Pressure01 > 0.08f && now >= st.NeckNextDripAt)
            {
                st.NeckNextDripAt = now + (dead ? 0.24f : 0.11f);
                EmitNeckBloodDrip(target, neckWorld, neckNormal, st.LastNeck.Pressure01);
            }
        }

        private static void EmitNeckBloodBurst(ArenaTarget target, Vector3 origin, Vector3 normal, Vector3 dir, bool initialImpact, float pulse, float pressure)
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode) return;
            ReconstructionDemo demo = ReconstructionDemo.Instance;
            if (demo == null || demo.Droplets == null) return;

            int srcId = target.Body != null ? target.Body.GetInstanceID() : target.GetInstanceID();
            Vector3 bodyVel = (target.Body != null && target.Body.Chest != null && target.Body.Chest.Body != null)
                ? Vector3.ClampMagnitude(target.Body.Chest.Body.velocity, 6f)
                : Vector3.zero;

            Optimization.OptimizationPatches.BypassDropletThrottle = true;
            try
            {
                Vector3 baseDir = (normal + Vector3.up * 0.22f).normalized;
                int drops = initialImpact ? 14 : Mathf.Clamp(Mathf.RoundToInt(2 + pulse * 4f), 2, 6);
                for (int i = 0; i < drops; i++)
                {
                    Vector3 spread = UnityEngine.Random.insideUnitSphere * (initialImpact ? 0.45f : 0.28f);
                    Vector3 jetDir = (baseDir + spread).normalized;
                    float spd = (initialImpact ? UnityEngine.Random.Range(1.8f, 4.0f) : UnityEngine.Random.Range(0.95f, 2.95f) * (0.45f + pulse * 0.85f)) * Mathf.Sqrt(Mathf.Max(0.12f, pressure));
                    float vol = initialImpact ? UnityEngine.Random.Range(0.18f, 0.48f) : UnityEngine.Random.Range(0.24f, 0.56f);
                    float diam = Mathf.Pow(6f * vol * 1e-6f / 3.14159265f, 1f / 3f) * UnityEngine.Random.Range(1.1f, 1.55f);
                    // sat = 0.98f produces vivid oxygenated bright-crimson arterial blood!
                    demo.Droplets.Emit(origin + normal * 0.015f, bodyVel + jetDir * spd, diam, vol, DropKind.Spray, srcId, 4.5f, 0f, 0.98f, 0, -1);
                }

                // Fine arterial mist puff on impact & strong heartbeats
                if (initialImpact || pulse > 0.65f)
                {
                    demo.Droplets.Emit(origin + normal * 0.03f, bodyVel + baseDir * 0.9f + UnityEngine.Random.insideUnitSphere * 0.25f,
                        initialImpact ? 0.14f : 0.08f, 0f, DropKind.Puff, srcId, 0.45f, 0f, 0.98f, 0, -1);
                }
            }
            finally
            {
                Optimization.OptimizationPatches.BypassDropletThrottle = false;
            }
        }

        private static void EmitNeckBloodDrip(ArenaTarget target, Vector3 origin, Vector3 normal, float pressure)
        {
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless || Application.isBatchMode) return;
            ReconstructionDemo demo = ReconstructionDemo.Instance;
            if (demo == null || demo.Droplets == null) return;

            int srcId = target.Body != null ? target.Body.GetInstanceID() : target.GetInstanceID();
            Vector3 bodyVel = (target.Body != null && target.Body.Chest != null && target.Body.Chest.Body != null)
                ? Vector3.ClampMagnitude(target.Body.Chest.Body.velocity, 5f)
                : Vector3.zero;

            Optimization.OptimizationPatches.BypassDropletThrottle = true;
            try
            {
                for (int i = 0; i < 2; i++)
                {
                    Vector3 offset = normal * 0.025f + UnityEngine.Random.insideUnitSphere * 0.03f;
                    Vector3 vel = bodyVel + normal * UnityEngine.Random.Range(0.15f, 0.55f) * pressure + Vector3.down * UnityEngine.Random.Range(0.15f, 0.45f);
                    float vol = UnityEngine.Random.Range(0.30f, 0.65f);
                    float diam = Mathf.Pow(6f * vol * 1e-6f / 3.14159265f, 1f / 3f) * 1.25f;
                    demo.Droplets.Emit(origin + offset, vel, diam, vol, DropKind.Drip, srcId, 4.5f, 0f, 0.94f, 0, -1);
                }
            }
            finally
            {
                Optimization.OptimizationPatches.BypassDropletThrottle = false;
            }
        }
    }
}

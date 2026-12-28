using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using UnityEngine;
using UnityEngine.AI;

namespace DummyWarMod.Civilians
{
    /// <summary>
    /// Live runtime Civilian controller supporting:
    /// - Adults (Man, Woman, Elderly) on native ArenaTarget active-ragdoll via ArenaTarget.IDriver (zero CombatBrain!)
    /// - Children (0.68x scale) on a dedicated scaled RagdollBody with lightweight kinematic articulated locomotion
    ///   that transitions seamlessly into full PhysX ragdoll if injured/killed!
    /// Never shoots back, never messes with Alpha/Bravo military ticket counters, and reacts realistically to battle.
    /// </summary>
    public sealed class CivilianAgent : MonoBehaviour
    {
        public CivilianProfile Profile { get; private set; }
        public CivilianModel Model { get; private set; }
        public AnatomyModel Anatomy { get; private set; }
        public RagdollBody Ragdoll { get; private set; }
        public ArenaTarget Target { get; private set; }
        public bool IsChildKinematics { get; private set; }

        public bool Alive => Ragdoll != null && !Ragdoll.Dead;
        public Vector3 Position => (Ragdoll != null && Ragdoll.Pelvis != null && Ragdoll.Pelvis.Body != null)
            ? Ragdoll.Pelvis.Body.position : transform.position;

        private Vector3 lastThreatPos;
        private float lastThreatAt = -100f;
        private Vector3 nearestSoldierPos;
        private bool hasNearestSoldier;
        private CoverPoint cachedBestCover;
        private bool cachedHasCoverNear;
        private Vector3 moveGoal;
        private bool hasMoveGoal;
        private float nextGoalThink;
        private float nextPathCalc;
        private NavMeshPath navPath;
        private readonly Vector3[] corners = new Vector3[24];
        private int cornerCount;
        private int cornerIdx;

        private CivilianStepOutput lastOut;
        private bool reportedHarm;
        private bool childReleased;
        private float childWalkPhase;
        private Vector3 childPos;
        private float childYaw;

        private Transform browLeftTf;
        private Transform browRightTf;
        private Transform mouthTf;
        private Transform facialHeadTf;
        private Vector3 browLeftRestPosition;
        private Vector3 browRightRestPosition;
        private Quaternion browLeftRestRotation;
        private Quaternion browRightRestRotation;
        private float mouthBaseScaleY;
        private float visibleBrowLift;
        private float visibleMouthOpening = 1f;
        private NeutralArrivalCue facialArrivalCue;
        private int facialCosmeticSeed;
        private int lastFacialFrame = -1;
        private float lastFacialTime;
        private float childBlinkElapsed;
        private Transform[] childFaceLayers;
        private Vector3[] childFaceRestScales;
        private MeshRenderer[] childFaceRenderers;
        private bool[] childFaceRestVisible;
        private static readonly string[] childFaceLayerNames =
        {
            "ChildEye_-1", "ChildIris_-1", "ChildPupil_-1",
            "ChildEye_1", "ChildIris_1", "ChildPupil_1"
        };

        private static readonly List<CoverPoint> coverScratch = new List<CoverPoint>(32);

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x)
                && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
                && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }

        public void Initialize(CivilianProfile profile, RagdollBody rag, ArenaTarget target, bool childKinematicMode)
        {
            Profile = profile;
            Model = new CivilianModel(profile);
            Anatomy = new AnatomyModel();
            Ragdoll = rag;
            Target = target;
            IsChildKinematics = childKinematicMode;
            navPath = new NavMeshPath();
            childPos = transform.position;
            childYaw = transform.eulerAngles.y;
            CacheFacialFeatures();

            if (Target != null)
            {
                Target.Body = rag;
                Target.CarryRifle = false;
                Target.PatrolEnabled = false;
                Target.AllowThreatRetreat = false;
                Target.WalkSpeed = profile.WalkSpeed;
                Target.RunSpeed = profile.RunSpeed;
                Target.StandHeight = profile.Kind == CivilianKind.Woman ? 0.94f : (profile.Kind == CivilianKind.Elderly ? 0.91f : 1.0f);
                // CRITICAL: Leave Target.Driver = null so ArenaTarget runs its full native active-ragdoll standing/walking balance!
                Target.Driver = null;

                // Explicitly unarmored civilian (no plate, no helmet!) via shared zero-alloc TacticalReflectionCache
                if (TacticalReflectionCache.TargetArmourLookedRef != null) TacticalReflectionCache.TargetArmourLookedRef(Target) = true;
                if (TacticalReflectionCache.TargetArmouredRef != null) TacticalReflectionCache.TargetArmouredRef(Target) = false;
                if (TacticalReflectionCache.TargetPlateRef != null) TacticalReflectionCache.TargetPlateRef(Target) = false;
                if (TacticalReflectionCache.TargetHelmetRef != null) TacticalReflectionCache.TargetHelmetRef(Target) = false;

                if (childKinematicMode)
                {
                    // Child uses custom 0.68x articulated gait so ArenaTarget adult PelvisHeight (>0.78m) doesn't fight it!
                    Target.enabled = false;
                }
            }
        }

        public void NotifyGunshotOrBlast(Vector3 source, float intensity = 1f)
        {
            if (!Alive || !IsFinite(source) || !IsFinite(Position)) return;
            if (float.IsNaN(intensity) || float.IsInfinity(intensity) || intensity <= 0f) return;
            float dSqr = (Position - source).sqrMagnitude;
            if (float.IsNaN(dSqr) || float.IsInfinity(dSqr) || dSqr > 7225f) return;
            float d = Mathf.Sqrt(dSqr);
            Model.OnGunshotOrBlast(d, intensity);
            lastThreatPos = source;
            lastThreatAt = Time.time;
            nextGoalThink = Mathf.Min(nextGoalThink, Time.time + 0.15f);
        }

        public void CacheFacialFeatures()
        {
            if (Ragdoll == null || Ragdoll.Head == null) return;
            Transform h = Ragdoll.Head.transform;
            if (facialHeadTf != h)
            {
                // Restore the previous decorative layers before discarding a recached head.
                if (childFaceLayers != null)
                {
                    for (int i = 0; i < childFaceLayers.Length; i++)
                    {
                        if (childFaceLayers[i] != null) childFaceLayers[i].localScale = childFaceRestScales[i];
                        if (childFaceRenderers[i] != null) childFaceRenderers[i].enabled = childFaceRestVisible[i];
                    }
                }
                facialHeadTf = h;
                facialCosmeticSeed = GetInstanceID();
                facialArrivalCue = default;
                childBlinkElapsed = 0f;
                visibleBrowLift = 0f;
                visibleMouthOpening = 1f;
                lastFacialFrame = -1;
                lastFacialTime = Time.time;
                browLeftTf = browRightTf = mouthTf = null;
                childFaceLayers = null;
                childFaceRestScales = null;
                childFaceRenderers = null;
                childFaceRestVisible = null;
            }

            // Native registration may recache adult faces; never rebase an already animated feature.
            Transform left = h.Find("Brow left");
            if (left != null && left != browLeftTf)
            {
                browLeftRestPosition = left.localPosition;
                browLeftRestRotation = left.localRotation;
            }
            browLeftTf = left;
            Transform right = h.Find("Brow right");
            if (right != null && right != browRightTf)
            {
                browRightRestPosition = right.localPosition;
                browRightRestRotation = right.localRotation;
            }
            browRightTf = right;
            Transform mouth = h.Find("Mouth");
            if (mouth != null && mouth != mouthTf) mouthBaseScaleY = mouth.localScale.y;
            mouthTf = mouth;

            if (!IsChildKinematics) return; // Native adult Eyes own their own animation.
            if (childFaceLayers == null)
            {
                childFaceLayers = new Transform[childFaceLayerNames.Length];
                childFaceRestScales = new Vector3[childFaceLayerNames.Length];
                childFaceRenderers = new MeshRenderer[childFaceLayerNames.Length];
                childFaceRestVisible = new bool[childFaceLayerNames.Length];
            }
            for (int i = 0; i < childFaceLayers.Length; i++)
            {
                Transform layer = h.Find(childFaceLayerNames[i]);
                MeshRenderer renderer = layer != null ? layer.GetComponent<MeshRenderer>() : null;
                if (layer != childFaceLayers[i] || renderer != childFaceRenderers[i])
                {
                    // A replaced or reparented child layer must not be left compressed or hidden.
                    if (childFaceLayers[i] != null) childFaceLayers[i].localScale = childFaceRestScales[i];
                    if (childFaceRenderers[i] != null) childFaceRenderers[i].enabled = childFaceRestVisible[i];
                    if (layer != null) childFaceRestScales[i] = layer.localScale;
                    childFaceRestVisible[i] = renderer != null && renderer.enabled;
                }
                childFaceLayers[i] = layer;
                childFaceRenderers[i] = renderer;
            }
        }

        private void AnimateFacialFear()
        {
            if (Ragdoll == null || Ragdoll.Head == null || GameMenu.Blocking || Time.timeScale <= 0f) return;
            int frame = Time.frameCount;
            if (frame == lastFacialFrame) return;
            float now = Time.time;
            // Scaled time, at most one sample per rendered frame. Do not catch up across a paused gap.
            float dt = CivilianFacialPresentationModel.ValidDelta(
                lastFacialFrame >= 0 && frame - lastFacialFrame == 1 ? now - lastFacialTime : Time.deltaTime);
            lastFacialFrame = frame;
            lastFacialTime = now;
            if (dt <= 0f) return;

            float fear = lastOut.Fear01;
            visibleBrowLift = Mathf.MoveTowards(visibleBrowLift,
                CivilianFacialPresentationModel.BrowLift01(fear), dt * 4.5f);
            bool neutral = lastOut.State == CivilianAiState.CalmWander && fear >= 0f && fear <= 0.12f;
            float arrival = NeutralArrivalCueModel.Step(ref facialArrivalCue, facialCosmeticSeed, neutral, dt);
            float lift = visibleBrowLift * 0.0055f;
            float tilt = visibleBrowLift * 14f;
            if (browLeftTf != null)
            {
                Vector3 pos = browLeftRestPosition;
                pos.y += lift + arrival * 0.0012f;
                browLeftTf.localPosition = pos;
                browLeftTf.localRotation = browLeftRestRotation * Quaternion.Euler(0f, 0f, tilt);
            }
            if (browRightTf != null)
            {
                Vector3 pos = browRightRestPosition;
                pos.y += lift + arrival * 0.0008f;
                browRightTf.localPosition = pos;
                browRightTf.localRotation = browRightRestRotation * Quaternion.Euler(0f, 0f, -tilt);
            }
            if (mouthTf != null && mouthBaseScaleY > 0.0001f)
            {
                bool mayOpen = Anatomy == null || !Anatomy.MouthJawDamaged;
                float opening = CivilianFacialPresentationModel.MouthOpeningMultiplier(fear, mayOpen);
                visibleMouthOpening = mayOpen ? Mathf.MoveTowards(visibleMouthOpening, opening, dt * 8f) : 1f;
                Vector3 ms = mouthTf.localScale;
                ms.y = mouthBaseScaleY * visibleMouthOpening;
                mouthTf.localScale = ms;
            }

            if (!IsChildKinematics || childFaceLayers == null) return;
            childBlinkElapsed += dt;
            bool allLayers = true;
            Transform currentHead = Ragdoll.Head.transform;
            for (int i = 0; i < childFaceLayers.Length; i++)
                if (childFaceLayers[i] == null || childFaceLayers[i].parent != currentHead ||
                    childFaceRenderers[i] == null || childFaceRenderers[i].transform != childFaceLayers[i] ||
                    !childFaceRestVisible[i]) allLayers = false;
            // Only a complete original child-eye set animates; otherwise restore every surviving layer.
            float blink = allLayers ? CivilianFacialPresentationModel.ChildBlinkScale(childBlinkElapsed, facialCosmeticSeed) : 1f;
            for (int i = 0; i < childFaceLayers.Length; i++)
            {
                Transform layer = childFaceLayers[i];
                if (layer == null) continue;
                // Cached exact names are eye/iris/pupil for each side.
                ChildBlinkLayerPose pose = CivilianFacialPresentationModel.ChildBlinkLayer(blink, i % 3 == 2);
                Vector3 rest = childFaceRestScales[i];
                rest.x *= pose.XMultiplier;
                rest.y *= pose.YMultiplier;
                layer.localScale = rest;
                MeshRenderer renderer = childFaceRenderers[i];
                if (renderer != null)
                {
                    bool visible = childFaceRestVisible[i] && pose.Visible;
                    if (renderer.enabled != visible) renderer.enabled = visible;
                }
            }
        }

        // Called by TacticalPatches when a bullet hits this civilian
        public void OnBulletHit(HitZone zone, Vector3 point, Vector3 direction, float energy)
        {
            if (!IsFinite(point)) point = Position;
            float safeEnergy = (float.IsNaN(energy) || float.IsInfinity(energy) || energy < 0f) ? 0f : energy;
            energy = safeEnergy;
            if (Model != null)
            {
                Model.OnGunshotOrBlast(1f, 2.0f);
            }
            Vector3 dirNorm = (IsFinite(direction) && direction.sqrMagnitude > 1e-6f) ? direction.normalized : Vector3.forward;
            lastThreatPos = point - dirNorm * 12f;
            lastThreatAt = Time.time;

            bool boneFractured = false;
            VoiceCategory vCat = VoiceCategory.PainHit;

            if (Anatomy != null && zone != null && Ragdoll != null)
            {
                AnatomicalRegion reg = MapRegion(zone.Region);
                int sideIdx = ResolveSideIndex(zone);
                Vector3 localEntry = zone.transform.InverseTransformPoint(point - dirNorm * 0.04f);
                Vector3 localExit = zone.transform.InverseTransformPoint(point + dirNorm * 0.30f);
                SimVec3 la = new SimVec3(localEntry.x, localEntry.y, localEntry.z);
                SimVec3 lb = new SimVec3(localExit.x, localExit.y, localExit.z);

                AnatomicalOrgan organs = AnatomyModel.TraceOrgans(reg, la, lb, sideIdx);
                BoneFractureFlags bones = AnatomyModel.TraceBones(reg, la, lb, sideIdx, energy);
                OrganHitOutcome outc = Anatomy.ApplyOrganDamage(organs, energy, bones);
                boneFractured = outc.BoneShatteredNow;

                if (boneFractured)
                {
                    TacticalTelemetry.BoneFracturesRecorded++;
                    WeaponAudioManager.PlayBoneFractureSnap(point, energy);
                }

                if (outc.ImmediateCollapse && Target != null && !IsChildKinematics
                    && Target.Phase != ActiveRagdollPhase.OnGround && Target.Phase != ActiveRagdollPhase.Falling)
                {
                    try { TacticalReflectionCache.TargetEnterPhase?.Invoke(Target, ActiveRagdollPhase.Falling); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("CivilianAgent.EnterFalling", ex); }
                }

                if (Target != null && !IsChildKinematics)
                {
                    Target.FearFrom = lastThreatPos;
                    Target.FearUntil = Time.time + 2.8f;
                }

                if (Anatomy.ThroatDamaged) vCat = VoiceCategory.ThroatChoke;
                else if (Anatomy.MouthJawDamaged) vCat = VoiceCategory.MouthMuffledGroan;
                else if (boneFractured) vCat = VoiceCategory.BoneShatterScream;
                else if (Anatomy.LungDamaged) vCat = VoiceCategory.LungWheezeCough;
            }

            BodyDeformationSystem.Instance?.DeformAtImpact(Target, zone, point, dirNorm, energy, isBluntArmorDent: false, boneFractured: boneFractured);
            Transform headTf = (Ragdoll != null && Ragdoll.Head != null) ? Ragdoll.Head.transform : transform;
            VoiceSoundManager.Instance?.TryPlayCivilianVoice(
                GetInstanceID(), headTf, Position, vCat, Profile.Kind, Alive,
                Anatomy != null && Anatomy.ThroatDamaged,
                Anatomy != null && Anatomy.MouthJawDamaged,
                Anatomy != null && Anatomy.LungDamaged);

            if (IsChildKinematics && !childReleased && Ragdoll != null)
            {
                ReleaseChildRagdoll(zone, dirNorm, energy);
                if (energy > 1.0f || zone == Ragdoll.Head || zone == Ragdoll.Chest)
                {
                    Ragdoll.Kill();
                }
            }

            if (!reportedHarm)
            {
                reportedHarm = true;
                CivilianManager.Instance?.NotifyCivilianHarmed(this, point);
            }
        }

        private void OnDestroy()
        {
            cachedBestCover = null;
            CivilianManager.All.Remove(this);
            if (CivilianManager.All.Count == 0) coverScratch.Clear();
        }

        private void ReleaseChildRagdoll(HitZone hitZone, Vector3 dirNorm, float energy)
        {
            if (childReleased || Ragdoll == null) return;
            childReleased = true;
            Ragdoll.Release();
            Rigidbody hitRb = (hitZone != null && hitZone.Body != null && !hitZone.Body.isKinematic)
                ? hitZone.Body
                : (Ragdoll.Chest != null ? Ragdoll.Chest.Body : null);
            if (hitRb != null && !hitRb.isKinematic && dirNorm.sqrMagnitude > 1e-4f)
            {
                float safeEnergy = (float.IsNaN(energy) || float.IsInfinity(energy)) ? 0f : energy;
                float imp = Mathf.Clamp(safeEnergy * 2.2f, 1.2f, 7.5f);
                hitRb.AddForce(dirNorm * imp, ForceMode.Impulse);
            }
        }

        private static AnatomicalRegion MapRegion(BodyRegion br)
        {
            switch (br)
            {
                case BodyRegion.Head: return AnatomicalRegion.Head;
                case BodyRegion.Chest: return AnatomicalRegion.Chest;
                case BodyRegion.Pelvis: return AnatomicalRegion.Pelvis;
                case BodyRegion.Thigh: return AnatomicalRegion.Thigh;
                case BodyRegion.Shin: return AnatomicalRegion.Shin;
                case BodyRegion.UpperArm: return AnatomicalRegion.UpperArm;
                case BodyRegion.Forearm: return AnatomicalRegion.Forearm;
                case BodyRegion.Hand: return AnatomicalRegion.Hand;
                default: return AnatomicalRegion.Foot;
            }
        }

        private int ResolveSideIndex(HitZone zone)
        {
            if (Ragdoll == null || zone == null) return 0;
            if ((Ragdoll.Thighs != null && Ragdoll.Thighs.Length > 1 && Ragdoll.Thighs[1] == zone)
                || (Ragdoll.Shins != null && Ragdoll.Shins.Length > 1 && Ragdoll.Shins[1] == zone)
                || (Ragdoll.Feet != null && Ragdoll.Feet.Length > 1 && Ragdoll.Feet[1] == zone)
                || (Ragdoll.UpperArms != null && Ragdoll.UpperArms.Length > 1 && Ragdoll.UpperArms[1] == zone)
                || (Ragdoll.Forearms != null && Ragdoll.Forearms.Length > 1 && Ragdoll.Forearms[1] == zone)
                || (Ragdoll.Hands != null && Ragdoll.Hands.Length > 1 && Ragdoll.Hands[1] == zone))
            {
                return 1;
            }
            return 0;
        }

        // Native FixedUpdate civilian AI driver for Adults (Man, Woman, Elderly) — feeds CombatOrders into ArenaTarget!
        private void FixedUpdate()
        {
            if (IsChildKinematics || !Alive || Target == null || Ragdoll == null || GameMenu.Blocking) return;
            float dt = Time.fixedDeltaTime;

            StepBrain(dt);

            bool bothArmsBroken = Anatomy != null && (Anatomy.ArmsParalyzed || (Anatomy.LeftArmBroken && Anatomy.RightArmBroken));
            bool anyLegBroken = Anatomy != null && (Anatomy.LegsParalyzed || Anatomy.LeftLegOrKneeBroken || Anatomy.RightLegOrKneeBroken);
            float legMult = Anatomy != null ? Anatomy.GetSnapshot().MoveSpeedMult : 1f;

            CombatOrders o = Target.Orders;
            o.Active = true;
            o.Carry = RifleCarry.Loose;
            o.Crouch = anyLegBroken ? 1f : lastOut.Crouch01;
            o.Hunch = lastOut.Hunch01;
            o.HandsUp = lastOut.HandsUp && !bothArmsBroken;
            o.HandsBehindHead = lastOut.CoverHeadOrEars && !lastOut.HandsUp && !bothArmsBroken;
            o.Panic = lastOut.Fear01 > 0.65f;
            o.Speed = lastOut.MoveSpeed * legMult;

            if (lastOut.MoveSpeed > 0.05f && hasMoveGoal)
            {
                Vector3 nextWp = AdvanceNavWaypoint(Position, moveGoal);
                Vector3 diff = nextWp - Position; diff.y = 0f;
                if (diff.sqrMagnitude > 0.2025f)
                {
                    o.Move = true;
                    o.MoveTo = nextWp;
                    o.Face = false;
                }
                else
                {
                    o.Move = false;
                    o.Face = false;
                }
            }
            else
            {
                o.Move = false;
                if (lastOut.State == CivilianAiState.HandsUpYield && hasNearestSoldier)
                {
                    o.Face = true;
                    o.FaceTo = nearestSoldierPos;
                }
                else if (Time.time - lastThreatAt < 10f)
                {
                    o.Face = true;
                    o.FaceTo = lastThreatPos;
                }
                else
                {
                    o.Face = false;
                }
            }

            Target.Orders = o;
            AnimateFacialFear();

            // Cover ears / head gesture ONLY with intact, non-paralyzed arms when cowering in shock or shelter
            if (lastOut.CoverHeadOrEars && (Anatomy == null || !Anatomy.ArmsParalyzed)
                && Ragdoll.Head != null && Ragdoll.Head.Body != null && Ragdoll.Hands != null && Ragdoll.Hands.Length >= 2)
            {
                Vector3 headPos = Ragdoll.Head.Body.position;
                Vector3 right = Ragdoll.Head.transform.right;
                for (int s = 0; s < 2; s++)
                {
                    if (Anatomy != null && (s == 0 ? Anatomy.LeftArmBroken : Anatomy.RightArmBroken)) continue;
                    HitZone h = Ragdoll.Hands[s];
                    if (h == null || h.Body == null || h.Body.isKinematic) continue;
                    float sgn = s == 0 ? -1f : 1f;
                    Vector3 targetPt = headPos + right * (sgn * 0.145f) + Vector3.up * 0.02f;
                    Vector3 err = targetPt - h.Body.position;
                    h.Body.AddForce(Vector3.ClampMagnitude(err * 95f - h.Body.velocity * 10f, 30f), ForceMode.Acceleration);
                }
            }
        }

        private void Update()
        {
            if (!IsChildKinematics || Ragdoll == null) return;
            if (!Alive || (Target != null && Target.Health < 65f))
            {
                if (!childReleased)
                {
                    ReleaseChildRagdoll(Ragdoll.Chest, Vector3.zero, 0f);
                }
                return;
            }
            if (childReleased) return;

            float dt = ModCameraUtil.SafeClampDt(Time.deltaTime);
            if (dt <= 0f || GameMenu.Blocking) return;

            StepBrain(dt);
            AnimateFacialFear();
            AnimateChildKinematic(dt);
        }

        private void StepBrain(float dt)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f) return;
            Vector3 pos = Position;
            if (!IsFinite(pos)) return;
            bool threatRecent = (Time.time - lastThreatAt) < 18f && IsFinite(lastThreatPos);

            // Scan nearest soldier + any close armed soldier aiming at this civilian
            float nearestSoldierDist = 999f;
            bool soldierAimingClose = false;
            hasNearestSoldier = false;
            if (TacticalCombatManager.Instance != null)
            {
                var allSoldiers = CombatBrain.All;
                for (int i = 0; i < allSoldiers.Count; i++)
                {
                    CombatBrain s = allSoldiers[i];
                    if (s == null || !s.Alive) continue;
                    Vector3 sp = TacticalCombatManager.SafePos(s);
                    float d = Vector3.Distance(pos, sp);
                    if (d < nearestSoldierDist)
                    {
                        nearestSoldierDist = d;
                        nearestSoldierPos = sp;
                        hasNearestSoldier = true;
                    }
                    if (d < 10f && s.Body != null && s.Body.Armed && s.Body.Body != null && s.Body.Body.Chest != null)
                    {
                        Vector3 fwd = s.Body.Body.Chest.transform.forward; fwd.y = 0f;
                        Vector3 toCiv = pos - sp; toCiv.y = 0f;
                        if (fwd.sqrMagnitude > 0.01f && toCiv.sqrMagnitude > 0.01f && Vector3.Angle(fwd, toCiv) < 35f)
                        {
                            Vector3 sEye = s.Body.Body.Head != null && s.Body.Body.Head.Body != null
                                ? s.Body.Body.Head.Body.position : (sp + Vector3.up * 1.45f);
                            Vector3 civEye = (Ragdoll != null && Ragdoll.Head != null && Ragdoll.Head.Body != null)
                                ? Ragdoll.Head.Body.position : (pos + Vector3.up * 1.35f);
                            Vector3 civFwd = (Ragdoll != null && Ragdoll.Head != null)
                                ? Ragdoll.Head.transform.forward : transform.forward;
                            civFwd.y = 0f;
                            float civAng = civFwd.sqrMagnitude > 0.01f ? Vector3.Angle(civFwd, -toCiv) : 0f;
                            bool civPerceives = VoicePerceptionModel.CanVisuallySpotTarget(
                                Alive, true, false, civAng, d, 100f, 10f,
                                TacticalCombatManager.HasClearThreatLineOfSight(sEye, civEye), closeProximityOverrideM: 3.5f);
                            if (civPerceives)
                            {
                                soldierAimingClose = true;
                                nearestSoldierPos = sp;
                                hasNearestSoldier = true;
                                if (Target != null && !IsChildKinematics && Target.Health < 88f)
                                {
                                    Target.FearFrom = sp;
                                    Target.FearUntil = Time.time + 1.4f;
                                }
                            }
                        }
                    }
                }
            }

            CivilianAgent nearChild = null;
            float nearChildDist = 16f;
            bool childExposedNear = false;
            CivilianAgent nearParent = null;
            float nearParentScore = float.MaxValue;
            CivilianAgent nearNeedy = null;
            float nearNeedyDist = 15f;

            var civs = CivilianManager.All;
            for (int i = 0; i < civs.Count; i++)
            {
                CivilianAgent c = civs[i];
                if (c == null || c == this || !c.Alive) continue;
                float d = Vector3.Distance(pos, c.Position);
                if (c.Profile.Kind == CivilianKind.Child && d < nearChildDist)
                {
                    nearChildDist = d;
                    nearChild = c;
                }
                if ((c.Profile.Kind == CivilianKind.Woman || c.Profile.Kind == CivilianKind.Man) && d < 18f)
                {
                    bool isProt = c.Profile.Personality == CivilianPersonality.ProtectiveParent;
                    bool incap = c.Model != null && (c.Model.State == CivilianAiState.WoundedCrawl || c.Model.State == CivilianAiState.FrozenShock);
                    float pScore = d - (isProt ? 6f : 0f) + (incap ? 10f : 0f);
                    if (pScore < nearParentScore)
                    {
                        nearParentScore = pScore;
                        nearParent = c;
                    }
                }
                if ((c.Profile.Kind == CivilianKind.Elderly || (c.Target != null && c.Target.Health < 70f)) && d < nearNeedyDist)
                {
                    bool alreadySheltered = c.Model != null && c.Model.State == CivilianAiState.ShelterCower;
                    if (!alreadySheltered)
                    {
                        nearNeedyDist = d;
                        nearNeedy = c;
                    }
                }
            }
            if (nearChild != null)
            {
                bool childSheltered = nearChild.Model != null && nearChild.Model.State == CivilianAiState.ShelterCower;
                childExposedNear = !childSheltered && nearChildDist > 2.4f;
            }

            if (Time.time >= nextGoalThink)
            {
                nextGoalThink = Time.time + UnityEngine.Random.Range(0.75f, 1.35f);
                cachedBestCover = null;
                cachedHasCoverNear = false;
                if (TacticalCombatManager.Instance != null)
                {
                    coverScratch.Clear();
                    TacticalCombatManager.Instance.CoverGrid.QueryRadius(pos.x, pos.z, 32f, coverScratch);
                    float bestScore = float.MaxValue;
                    float curThreatDist = threatRecent ? Vector3.Distance(pos, lastThreatPos) : 0f;
                    for (int i = 0; i < coverScratch.Count; i++)
                    {
                        CoverPoint cp = coverScratch[i];
                        if (cp == null) continue;
                        if (Mathf.Abs(cp.Position.y - pos.y) > 3.5f) continue;
                        cachedHasCoverNear = true;
                        float d = Vector3.Distance(pos, cp.Position);
                        float sc = d;
                        if (threatRecent)
                        {
                            bool protects = cp.Protects(lastThreatPos);
                            float cpThreatDist = Vector3.Distance(cp.Position, lastThreatPos);
                            if (!protects && cpThreatDist < curThreatDist + 4f) continue;
                            sc += protects ? -12f : 6f;
                            if (cpThreatDist < curThreatDist - 2f && cpThreatDist < 12f) sc += 10f;
                        }
                        if (d < 2.2f) sc -= 3f; // Hysteresis to stay in current good cover
                        if (sc < bestScore) { bestScore = sc; cachedBestCover = cp; }
                    }
                }
            }

            bool inCover = false;
            if (cachedBestCover != null)
            {
                if ((pos - cachedBestCover.Position).sqrMagnitude < 4.84f && (!threatRecent || cachedBestCover.Protects(lastThreatPos)))
                {
                    inCover = true;
                }
            }
            if (!inCover && Profile.Kind == CivilianKind.Child && nearParent != null
                && nearParent.Model != null && nearParent.Model.State == CivilianAiState.ShelterCower
                && (pos - nearParent.Position).sqrMagnitude < 4.84f)
            {
                inCover = true;
            }

            float inj = (Target != null) ? Mathf.Clamp01(1f - Target.Health / 100f) : 0f;
            float gunDist = (Time.time - lastThreatAt < 20f) ? Vector3.Distance(pos, lastThreatPos) : 999f;

            CivilianAiState prevState = Model.State;
            lastOut = Model.Step(new CivilianStepInput
            {
                Dt = dt,
                NearestGunshotDist = gunDist,
                TimeSinceGunshot = Time.time - lastThreatAt,
                NearestSoldierDist = nearestSoldierDist,
                SoldierAimingClose = soldierAimingClose,
                HasCoverNearby = cachedHasCoverNear,
                InCover = inCover,
                HasChildNearby = nearChild != null,
                ChildExposedNearby = childExposedNear,
                HasParentNearby = nearParent != null,
                HasNeedyCivilianNearby = nearNeedy != null,
                InjurySeverity = inj
            });

            if (prevState == CivilianAiState.CalmWander && lastOut.State != CivilianAiState.CalmWander)
            {
                TacticalTelemetry.CivilianEvacEvents++;
                Transform headTf = (Ragdoll != null && Ragdoll.Head != null) ? Ragdoll.Head.transform : transform;
                VoiceCategory vc = lastOut.State == CivilianAiState.HandsUpYield ? VoiceCategory.CivilianPlead : VoiceCategory.CivilianPanic;
                VoiceSoundManager.Instance?.TryPlayCivilianVoice(GetInstanceID(), headTf, pos, vc, Profile.Kind, Alive,
                    Anatomy != null && Anatomy.ThroatDamaged, Anatomy != null && Anatomy.MouthJawDamaged, Anatomy != null && Anatomy.LungDamaged);
            }
            else if (lastOut.State == CivilianAiState.HandsUpYield && prevState != CivilianAiState.HandsUpYield)
            {
                Transform headTf = (Ragdoll != null && Ragdoll.Head != null) ? Ragdoll.Head.transform : transform;
                VoiceSoundManager.Instance?.TryPlayCivilianVoice(GetInstanceID(), headTf, pos, VoiceCategory.CivilianPlead, Profile.Kind, Alive,
                    Anatomy != null && Anatomy.ThroatDamaged, Anatomy != null && Anatomy.MouthJawDamaged, Anatomy != null && Anatomy.LungDamaged);
            }

            // Pick concrete spatial destination for current civilian state
            if (lastOut.State == CivilianAiState.FollowParent && nearParent != null)
            {
                moveGoal = nearParent.Position;
                hasMoveGoal = true;
            }
            else if (lastOut.State == CivilianAiState.ProtectChild && nearChild != null)
            {
                if ((pos - nearChild.Position).sqrMagnitude > 5.76f)
                {
                    moveGoal = nearChild.Position;
                    hasMoveGoal = true;
                }
                else if (cachedBestCover != null)
                {
                    moveGoal = cachedBestCover.Position;
                    hasMoveGoal = true;
                }
                else if (!hasMoveGoal || (pos - moveGoal).sqrMagnitude < 4.84f)
                {
                    TryPickFleeGoal(pos);
                }
            }
            else if (lastOut.State == CivilianAiState.HelpElderlyOrWounded && nearNeedy != null)
            {
                if ((pos - nearNeedy.Position).sqrMagnitude > 5.76f)
                {
                    moveGoal = nearNeedy.Position;
                    hasMoveGoal = true;
                }
                else if (cachedBestCover != null)
                {
                    moveGoal = cachedBestCover.Position;
                    hasMoveGoal = true;
                }
                else if (!hasMoveGoal || (pos - moveGoal).sqrMagnitude < 4.84f)
                {
                    TryPickFleeGoal(pos);
                }
            }
            else if (lastOut.State == CivilianAiState.FleeToCover || lastOut.State == CivilianAiState.WoundedCrawl)
            {
                if (cachedBestCover != null)
                {
                    moveGoal = cachedBestCover.Position;
                    hasMoveGoal = true;
                }
                else if (!hasMoveGoal || (pos - moveGoal).sqrMagnitude < 4.84f)
                {
                    TryPickFleeGoal(pos);
                }
            }
            else if (lastOut.State == CivilianAiState.CalmWander)
            {
                if (!hasMoveGoal || (pos - moveGoal).sqrMagnitude < 2.56f)
                {
                    Vector2 rnd = UnityEngine.Random.insideUnitCircle * 10f;
                    Vector3 probe = pos + new Vector3(rnd.x, 0f, rnd.y);
                    if (NavMesh.SamplePosition(probe, out NavMeshHit hit, 5f, -1))
                    {
                        moveGoal = hit.position;
                        hasMoveGoal = true;
                    }
                }
            }
        }

        private void TryPickFleeGoal(Vector3 pos)
        {
            Vector3 away = pos - lastThreatPos; away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = transform.forward;
            away.Normalize();

            // Probe straight away, then +-45 deg if blocked by map boundary/walls
            for (int attempt = 0; attempt < 3; attempt++)
            {
                Vector3 dir = away;
                if (attempt == 1) dir = Quaternion.Euler(0f, 45f, 0f) * away;
                else if (attempt == 2) dir = Quaternion.Euler(0f, -45f, 0f) * away;

                Vector3 probe = pos + dir * 18f;
                if (NavMesh.SamplePosition(probe, out NavMeshHit hit, 8f, -1)
                    && (pos - hit.position).sqrMagnitude > 12.25f)
                {
                    moveGoal = hit.position;
                    hasMoveGoal = true;
                    return;
                }
            }
        }

        private Vector3 AdvanceNavWaypoint(Vector3 from, Vector3 goal)
        {
            if (Time.time >= nextPathCalc || cornerCount == 0)
            {
                nextPathCalc = Time.time + 0.85f;
                cornerCount = 0;
                cornerIdx = 0;
                if (NavMesh.SamplePosition(from, out NavMeshHit hs, 4f, -1)
                    && NavMesh.SamplePosition(goal, out NavMeshHit hg, 4f, -1)
                    && NavMesh.CalculatePath(hs.position, hg.position, -1, navPath)
                    && navPath.status != NavMeshPathStatus.PathInvalid)
                {
                    cornerCount = navPath.GetCornersNonAlloc(corners);
                    cornerIdx = cornerCount > 1 ? 1 : 0;
                }
            }
            if (cornerCount == 0) return goal;
            while (cornerIdx < cornerCount - 1)
            {
                Vector3 d = corners[cornerIdx] - from; d.y = 0f;
                if (d.sqrMagnitude < 0.4225f) cornerIdx++;
                else break;
            }
            return corners[cornerIdx];
        }

        private void AnimateChildKinematic(float dt)
        {
            float spd = lastOut.MoveSpeed;
            bool moving = false;

            if (spd > 0.05f && hasMoveGoal)
            {
                Vector3 wp = AdvanceNavWaypoint(childPos, moveGoal);
                Vector3 delta = wp - childPos; delta.y = 0f;
                float distSqr = delta.sqrMagnitude;
                if (distSqr > 0.1225f)
                {
                    float dist = Mathf.Sqrt(distSqr);
                    Vector3 dir = delta / dist;
                    Vector3 stepPos = childPos + dir * Mathf.Min(dist, spd * dt);
                    if (NavMesh.SamplePosition(stepPos, out NavMeshHit hit, 1.5f, -1))
                        stepPos.y = hit.position.y;
                    else if (Physics.Raycast(stepPos + Vector3.up * 1.5f, Vector3.down, out RaycastHit rh, 4f, -261, QueryTriggerInteraction.Ignore))
                        stepPos.y = rh.point.y;

                    childPos = stepPos;
                    float targetYaw = Mathf.Atan2(dir.x, dir.z) * 57.29578f;
                    childYaw = Mathf.MoveTowardsAngle(childYaw, targetYaw, 360f * dt);
                    childWalkPhase += dt * spd * 4.4f;
                    moving = true;
                }
            }

            if (!moving)
            {
                Vector3 lookTarget = Vector3.zero;
                bool shouldFace = false;
                if (lastOut.State == CivilianAiState.HandsUpYield && hasNearestSoldier)
                {
                    lookTarget = nearestSoldierPos;
                    shouldFace = true;
                }
                else if (lastOut.State == CivilianAiState.AlertLook && Time.time - lastThreatAt < 10f)
                {
                    lookTarget = lastThreatPos;
                    shouldFace = true;
                }
                if (shouldFace)
                {
                    Vector3 toLook = lookTarget - childPos; toLook.y = 0f;
                    if (toLook.sqrMagnitude > 0.01f)
                    {
                        float targetYaw = Mathf.Atan2(toLook.x, toLook.z) * 57.29578f;
                        childYaw = Mathf.MoveTowardsAngle(childYaw, targetYaw, 300f * dt);
                    }
                }
            }

            // Anatomically articulated limb posing around exact hip/knee/shoulder/elbow joint pivots!
            float swing = moving ? Mathf.Sin(childWalkPhase) * 32f : 0f;
            float kneeBend = lastOut.Crouch01 * 56f;
            float hunch = lastOut.Hunch01 * 24f;
            float sc = Profile.BodyScale;

            // Compute exact vertical drop from hip->knee->ankle bend so feet stay planted on the ground (no floor sinking!)
            float thighBendRad = (kneeBend * 0.55f) * 0.017453292f;
            float shinNetRad = (kneeBend * 0.45f) * 0.017453292f;
            float straightLeg = (0.40f + 0.385f) * sc;
            float bentLeg = (0.40f * Mathf.Cos(thighBendRad) + 0.385f * Mathf.Cos(shinNetRad)) * sc;
            float crouchDrop = Mathf.Max(0f, straightLeg - bentLeg);
            transform.SetPositionAndRotation(childPos - Vector3.up * crouchDrop, Quaternion.Euler(0f, childYaw, 0f));

            Vector3 pelvisPos = new Vector3(0f, 0.985f, 0f) * sc;
            Quaternion chestRot = Quaternion.Euler(hunch, 0f, 0f);
            Vector3 spinePivot = new Vector3(0f, 1.09f, 0f) * sc;
            if (Ragdoll.Pelvis != null) { Ragdoll.Pelvis.transform.localPosition = pelvisPos; Ragdoll.Pelvis.transform.localRotation = Quaternion.identity; }
            if (Ragdoll.Chest != null)
            {
                Ragdoll.Chest.transform.localPosition = spinePivot + chestRot * (new Vector3(0f, 1.265f - 1.09f, 0f) * sc);
                Ragdoll.Chest.transform.localRotation = chestRot;
            }
            if (Ragdoll.Head != null)
            {
                Vector3 headBase = spinePivot + chestRot * (new Vector3(0f, 1.675f - 1.09f, 0f) * sc);
                Ragdoll.Head.transform.localPosition = headBase;
                Ragdoll.Head.transform.localRotation = Quaternion.Euler(lastOut.CoverHeadOrEars ? 22f : (hunch * 0.4f), 0f, 0f);
            }

            for (int i = 0; i < 2; i++)
            {
                float sgn = i == 0 ? -1f : 1f;
                float legAng = (i == 0 ? swing : -swing) - kneeBend * 0.55f;
                float shinAng = Mathf.Max(0f, (i == 0 ? -swing : swing) * 0.7f) + kneeBend;

                // Hip -> Thigh -> Knee -> Shin -> Foot chain
                Vector3 hipPivot = new Vector3(sgn * 0.105f, 0.90f, 0f) * sc;
                Quaternion thighRot = Quaternion.Euler(legAng, 0f, 0f);
                Vector3 thighCenter = hipPivot + thighRot * (new Vector3(0f, -0.20f, 0f) * sc);
                Vector3 kneePivot = hipPivot + thighRot * (new Vector3(0f, -0.40f, 0f) * sc);
                Quaternion shinRot = thighRot * Quaternion.Euler(shinAng, 0f, 0f);
                Vector3 shinCenter = kneePivot + shinRot * (new Vector3(0f, -0.1925f, 0f) * sc);
                Vector3 anklePivot = kneePivot + shinRot * (new Vector3(0f, -0.385f, 0f) * sc);
                Vector3 footCenter = anklePivot + shinRot * (new Vector3(0f, -0.05f, 0.06f) * sc);

                if (Ragdoll.Thighs[i] != null) { Ragdoll.Thighs[i].transform.localPosition = thighCenter; Ragdoll.Thighs[i].transform.localRotation = thighRot; }
                if (Ragdoll.Shins[i] != null) { Ragdoll.Shins[i].transform.localPosition = shinCenter; Ragdoll.Shins[i].transform.localRotation = shinRot; }
                if (Ragdoll.Feet[i] != null) { Ragdoll.Feet[i].transform.localPosition = footCenter; Ragdoll.Feet[i].transform.localRotation = shinRot; }

                // Shoulder -> UpperArm -> Elbow -> Forearm -> Hand chain
                float armSwing = i == 0 ? -swing * 0.65f : swing * 0.65f;
                float armPitch = lastOut.HandsUp ? -148f : (lastOut.CoverHeadOrEars ? -128f : armSwing);
                float armRoll = lastOut.CoverHeadOrEars ? (-sgn * 34f) : (lastOut.HandsUp ? (-sgn * 14f) : 0f);
                float elbowPitch = lastOut.CoverHeadOrEars ? -88f : (lastOut.HandsUp ? -18f : -16f);

                Vector3 shoulderPivot = spinePivot + chestRot * (new Vector3(sgn * 0.255f, 1.375f - 1.09f, 0f) * sc);
                Quaternion upperRot = chestRot * Quaternion.Euler(armPitch, 0f, armRoll);
                Vector3 upperCenter = shoulderPivot + upperRot * (new Vector3(0f, -0.145f, 0f) * sc);
                Vector3 elbowPivot = shoulderPivot + upperRot * (new Vector3(0f, -0.29f, 0f) * sc);
                Quaternion foreRot = upperRot * Quaternion.Euler(elbowPitch, 0f, 0f);
                Vector3 foreCenter = elbowPivot + foreRot * (new Vector3(0f, -0.145f, 0f) * sc);
                Vector3 wristPivot = elbowPivot + foreRot * (new Vector3(0f, -0.285f, 0f) * sc);
                Vector3 handCenter = wristPivot + foreRot * (new Vector3(0f, -0.07f, 0.01f) * sc);

                if (Ragdoll.UpperArms[i] != null) { Ragdoll.UpperArms[i].transform.localPosition = upperCenter; Ragdoll.UpperArms[i].transform.localRotation = upperRot; }
                if (Ragdoll.Forearms[i] != null) { Ragdoll.Forearms[i].transform.localPosition = foreCenter; Ragdoll.Forearms[i].transform.localRotation = foreRot; }
                if (Ragdoll.Hands[i] != null) { Ragdoll.Hands[i].transform.localPosition = handCenter; Ragdoll.Hands[i].transform.localRotation = foreRot; }
            }
        }
    }
}

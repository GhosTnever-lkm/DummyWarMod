using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using HarmonyLib;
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
        private float browBaseY;
        private float mouthBaseScaleY;

        private static readonly FieldInfo fiArmourLooked = AccessTools.Field(typeof(ArenaTarget), "armourLooked");
        private static readonly FieldInfo fiArmoured = AccessTools.Field(typeof(ArenaTarget), "armoured");
        private static readonly FieldInfo fiPlate = AccessTools.Field(typeof(ArenaTarget), "plate");
        private static readonly FieldInfo fiHelmet = AccessTools.Field(typeof(ArenaTarget), "helmet");
        private static readonly MethodInfo miTargetEnterPhase = AccessTools.Method(typeof(ArenaTarget), "Enter", new[] { typeof(ActiveRagdollPhase) });
        private static readonly List<CoverPoint> coverScratch = new List<CoverPoint>(32);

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

                // Explicitly unarmored civilian (no plate, no helmet!)
                fiArmourLooked?.SetValue(Target, true);
                fiArmoured?.SetValue(Target, false);
                fiPlate?.SetValue(Target, false);
                fiHelmet?.SetValue(Target, false);

                if (childKinematicMode)
                {
                    // Child uses custom 0.68x articulated gait so ArenaTarget adult PelvisHeight (>0.78m) doesn't fight it!
                    Target.enabled = false;
                }
            }
        }

        public void NotifyGunshotOrBlast(Vector3 source, float intensity = 1f)
        {
            if (!Alive) return;
            float d = Vector3.Distance(Position, source);
            if (d > 85f) return;
            Model.OnGunshotOrBlast(d, intensity);
            lastThreatPos = source;
            lastThreatAt = Time.time;
            nextGoalThink = Mathf.Min(nextGoalThink, Time.time + 0.15f);
        }

        public void CacheFacialFeatures()
        {
            if (Ragdoll == null || Ragdoll.Head == null) return;
            Transform h = Ragdoll.Head.transform;
            browLeftTf = h.Find("Brow left");
            browRightTf = h.Find("Brow right");
            mouthTf = h.Find("Mouth");
            if (browLeftTf != null) browBaseY = browLeftTf.localPosition.y;
            if (mouthTf != null) mouthBaseScaleY = mouthTf.localScale.y;
        }

        private void AnimateFacialFear()
        {
            if (Ragdoll == null || Ragdoll.Head == null) return;
            float fear = Mathf.Clamp01(lastOut.Fear01);
            if (browLeftTf != null && browRightTf != null && browBaseY > 0.0001f)
            {
                float lift = fear * 0.0055f;
                float tilt = 5f + fear * 14f;
                Vector3 lp = browLeftTf.localPosition; lp.y = browBaseY + lift; browLeftTf.localPosition = lp;
                Vector3 rp = browRightTf.localPosition; rp.y = browBaseY + lift; browRightTf.localPosition = rp;
                browLeftTf.localRotation = Quaternion.Euler(0f, 0f, tilt);
                browRightTf.localRotation = Quaternion.Euler(0f, 0f, -tilt);
            }
            if (mouthTf != null && mouthBaseScaleY > 0.0001f)
            {
                Vector3 ms = mouthTf.localScale;
                bool open = fear > 0.55f && (Anatomy == null || !Anatomy.MouthJawDamaged);
                ms.y = mouthBaseScaleY * (open ? (1f + fear * 1.45f) : 1f);
                mouthTf.localScale = ms;
            }
        }

        // Called by TacticalPatches when a bullet hits this civilian
        public void OnBulletHit(HitZone zone, Vector3 point, Vector3 direction, float energy)
        {
            if (Model != null)
            {
                Model.OnGunshotOrBlast(1f, 2.0f);
            }
            Vector3 dirNorm = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.forward;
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
                    try { miTargetEnterPhase?.Invoke(Target, new object[] { ActiveRagdollPhase.Falling }); }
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
                childReleased = true;
                Ragdoll.Release();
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
                if (diff.magnitude > 0.45f)
                {
                    o.Move = true;
                    o.MoveTo = nextWp;
                }
                else
                {
                    o.Move = false;
                }
            }
            else
            {
                o.Move = false;
                if (Time.time - lastThreatAt < 10f)
                {
                    o.Face = true;
                    o.FaceTo = lastThreatPos;
                }
            }

            Target.Orders = o;
            AnimateFacialFear();

            // Cover ears / head gesture ONLY with intact, non-paralyzed arms when cowering in shock or shelter
            if (lastOut.CoverHeadOrEars && (Anatomy == null || !Anatomy.ArmsParalyzed)
                && Ragdoll.Head != null && Ragdoll.Hands != null && Ragdoll.Hands.Length >= 2)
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
            if (!Alive || childReleased) return;

            float dt = Time.deltaTime;
            if (dt <= 0f || GameMenu.Blocking) return;

            StepBrain(dt);
            AnimateFacialFear();
            AnimateChildKinematic(dt);
        }

        private void StepBrain(float dt)
        {
            Vector3 pos = Position;
            bool inCover = false;
            bool hasCoverNear = false;
            CoverPoint bestCover = null;

            // Scan nearest soldier + nearby parent/child/elderly
            float nearestSoldierDist = 999f;
            bool soldierAimingClose = false;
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
                        if (d < 10f && s.Body != null && s.Body.Armed && s.Body.Body != null && s.Body.Body.Chest != null)
                        {
                            Vector3 fwd = s.Body.Body.Chest.transform.forward; fwd.y = 0f;
                            Vector3 toCiv = pos - sp; toCiv.y = 0f;
                            if (fwd.sqrMagnitude > 0.01f && toCiv.sqrMagnitude > 0.01f && Vector3.Angle(fwd, toCiv) < 35f)
                            {
                                soldierAimingClose = true;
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
            CivilianAgent nearParent = null;
            CivilianAgent nearNeedy = null;
            var civs = CivilianManager.All;
            for (int i = 0; i < civs.Count; i++)
            {
                CivilianAgent c = civs[i];
                if (c == null || c == this || !c.Alive) continue;
                float d = Vector3.Distance(pos, c.Position);
                if (c.Profile.Kind == CivilianKind.Child && d < 16f && nearChild == null) nearChild = c;
                if ((c.Profile.Kind == CivilianKind.Woman || c.Profile.Kind == CivilianKind.Man) && d < 18f && nearParent == null) nearParent = c;
                if ((c.Profile.Kind == CivilianKind.Elderly || (c.Target != null && c.Target.Health < 70f)) && d < 15f && nearNeedy == null) nearNeedy = c;
            }

            if (Time.time >= nextGoalThink)
            {
                nextGoalThink = Time.time + UnityEngine.Random.Range(0.75f, 1.35f);
                if (TacticalCombatManager.Instance != null)
                {
                    coverScratch.Clear();
                    TacticalCombatManager.Instance.CoverGrid.QueryRadius(pos.x, pos.z, 32f, coverScratch);
                    float bestScore = float.MaxValue;
                    for (int i = 0; i < coverScratch.Count; i++)
                    {
                        CoverPoint cp = coverScratch[i];
                        if (cp == null) continue;
                        float d = Vector3.Distance(pos, cp.Position);
                        if (d < 2.2f) inCover = true;
                        hasCoverNear = true;
                        float awayBonus = (Time.time - lastThreatAt < 18f && cp.Protects(lastThreatPos)) ? -10f : 0f;
                        float sc = d + awayBonus;
                        if (sc < bestScore) { bestScore = sc; bestCover = cp; }
                    }
                }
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
                HasCoverNearby = hasCoverNear,
                InCover = inCover,
                HasChildNearby = nearChild != null,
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
                float dChild = Vector3.Distance(pos, nearChild.Position);
                if (dChild > 2.4f)
                {
                    moveGoal = nearChild.Position;
                    hasMoveGoal = true;
                }
                else if (bestCover != null)
                {
                    moveGoal = bestCover.Position;
                    hasMoveGoal = true;
                }
            }
            else if (lastOut.State == CivilianAiState.HelpElderlyOrWounded && nearNeedy != null)
            {
                moveGoal = nearNeedy.Position;
                hasMoveGoal = true;
            }
            else if (lastOut.State == CivilianAiState.FleeToCover || lastOut.State == CivilianAiState.WoundedCrawl)
            {
                if (bestCover != null)
                {
                    moveGoal = bestCover.Position;
                    hasMoveGoal = true;
                }
                else if (!hasMoveGoal || Vector3.Distance(pos, moveGoal) < 2.2f)
                {
                    Vector3 away = pos - lastThreatPos; away.y = 0f;
                    if (away.sqrMagnitude < 0.01f) away = transform.forward;
                    Vector3 probe = pos + away.normalized * 18f;
                    if (NavMesh.SamplePosition(probe, out NavMeshHit hit, 8f, -1))
                    {
                        moveGoal = hit.position;
                        hasMoveGoal = true;
                    }
                }
            }
            else if (lastOut.State == CivilianAiState.CalmWander)
            {
                if (!hasMoveGoal || Vector3.Distance(pos, moveGoal) < 1.6f)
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
                if (d.magnitude < 0.65f) cornerIdx++;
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
                float dist = delta.magnitude;
                if (dist > 0.35f)
                {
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

            float crouchDrop = lastOut.Crouch01 * 0.18f;
            float sc = Profile.BodyScale;
            transform.SetPositionAndRotation(childPos - Vector3.up * crouchDrop, Quaternion.Euler(0f, childYaw, 0f));

            // Anatomically articulated limb posing around exact hip/knee/shoulder/elbow joint pivots!
            float swing = moving ? Mathf.Sin(childWalkPhase) * 32f : 0f;
            float kneeBend = lastOut.Crouch01 * 48f;
            float hunch = lastOut.Hunch01 * 24f;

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

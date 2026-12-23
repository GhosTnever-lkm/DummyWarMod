using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using UnityEngine;

namespace DummyWarMod.Tactics.TerminalBallistics
{
    /// <summary>
    /// Child anatomical hitbox/trigger component placed strictly on AnatomyLayer (29),
    /// with NO Rigidbody and NO Joint of its own (all physics stay on parent ragdoll HitZone segments).
    /// Registered in a static O(1) dictionary keyed by Collider.GetInstanceID() for zero-GC ballistic lookup.
    /// </summary>
    public sealed class AnatomyZoneCollider : MonoBehaviour
    {
        public const int AnatomyLayer = 29;
        public const int AnatomyLayerMask = 1 << AnatomyLayer;

        private static readonly Dictionary<int, AnatomyZoneCollider> byColliderId = new Dictionary<int, AnatomyZoneCollider>(4096);
        private static bool layerMatrixConfigured;

        public ArenaTarget OwnerTarget;
        public HitZone ParentHitZone;
        public Rigidbody ParentRigidbody;
        public Collider TriggerCollider;
        public TissueSpec Spec;
        public AnatomicalOrgan OrganFlag;
        public BoneFractureFlags BoneFlag;
        public bool IsVessel;
        public int LimbSide = -1;

        private int registeredColliderId;

        public static void EnsureLayerIsolation()
        {
            if (layerMatrixConfigured) return;
            layerMatrixConfigured = true;
            try
            {
                for (int l = 0; l < 32; l++)
                {
                    Physics.IgnoreLayerCollision(AnatomyLayer, l, true);
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("AnatomyZoneCollider.IgnoreLayerCollision", ex);
            }
        }

        public static bool TryGet(Collider col, out AnatomyZoneCollider zone)
        {
            if (col == null)
            {
                zone = null;
                return false;
            }
            return byColliderId.TryGetValue(col.GetInstanceID(), out zone) && zone != null;
        }

        public static void ClearAllRegistrations()
        {
            byColliderId.Clear();
        }

        public void RegisterCollider()
        {
            if (TriggerCollider == null) return;
            registeredColliderId = TriggerCollider.GetInstanceID();
            byColliderId[registeredColliderId] = this;
        }

        private void OnDestroy()
        {
            if (registeredColliderId != 0)
            {
                if (byColliderId.TryGetValue(registeredColliderId, out var existing) && existing == this)
                {
                    byColliderId.Remove(registeredColliderId);
                }
                registeredColliderId = 0;
            }
        }
    }

    /// <summary>
    /// Builds and manages child anatomical trigger colliders (organs, skeletal bones, and thickened
    /// blood vessels) attached to a RagdollBody's existing HitZone segments.
    /// Zero extra Rigidbodies or Joints; supports instant LOD enable/disable for 100v100 performance.
    /// </summary>
    public sealed class AnatomyHitboxRig : MonoBehaviour
    {
        private readonly List<Collider> childColliders = new List<Collider>(32);
        private readonly List<AnatomyZoneCollider> childZones = new List<AnatomyZoneCollider>(32);
        private bool built;
        private bool rigEnabled = true;
        private ArenaTarget boundTarget;

        public const int MaxActiveAnatomyRigs = 20;
        private static int activeRigCount;

        public bool IsBuilt => built;
        public bool IsRigEnabled => rigEnabled;

        public static void ResetActiveCount()
        {
            activeRigCount = 0;
        }

        public static AnatomyHitboxRig EnsureOn(RagdollBody rag, ArenaTarget target = null, bool respectBudget = false)
        {
            if (rag == null) return null;
            if (!ModConfig.EnablePhysicalAnatomyBallistics.Value || !ModConfig.EnableDeepAnatomy.Value)
                return null;

            AnatomyHitboxRig rig = rag.GetComponent<AnatomyHitboxRig>();
            if (rig == null)
            {
                if (respectBudget && activeRigCount >= MaxActiveAnatomyRigs) return null;
                rig = rag.gameObject.AddComponent<AnatomyHitboxRig>();
            }
            if (!rig.built)
            {
                if (respectBudget && activeRigCount >= MaxActiveAnatomyRigs) return rig;
                rig.BuildFor(rag, target != null ? target : rag.GetComponent<ArenaTarget>());
                if (rig.rigEnabled) activeRigCount++;
            }
            else if (target != null)
            {
                rig.BindOwnerTarget(target);
            }
            return rig;
        }

        public static void SetActiveOn(RagdollBody rag, ArenaTarget target, bool active)
        {
            if (rag == null) return;
            if (active)
            {
                AnatomyHitboxRig rig = EnsureOn(rag, target, respectBudget: false);
                rig?.SetRigActive(true);
            }
            else
            {
                AnatomyHitboxRig rig = rag.GetComponent<AnatomyHitboxRig>();
                rig?.SetRigActive(false);
            }
        }

        public void BindOwnerTarget(ArenaTarget target)
        {
            // LOD refresh calls EnsureOn repeatedly. Rebind only when a pooled body changes owner.
            if (target == null || ReferenceEquals(boundTarget, target)) return;
            boundTarget = target;
            for (int i = 0; i < childZones.Count; i++)
            {
                if (childZones[i] != null) childZones[i].OwnerTarget = target;
            }
        }

        public void SetRigActive(bool active)
        {
            if (!built) return;
            if (rigEnabled == active) return;
            rigEnabled = active;
            activeRigCount = Mathf.Max(0, activeRigCount + (active ? 1 : -1));
            for (int i = 0; i < childColliders.Count; i++)
            {
                Collider c = childColliders[i];
                if (c != null) c.enabled = active;
            }
        }

        private void OnDestroy()
        {
            if (built && rigEnabled)
            {
                rigEnabled = false;
                activeRigCount = Mathf.Max(0, activeRigCount - 1);
            }
        }

        public void CollectColliderIdsForSegment(HitZone segment, HashSet<int> dest)
        {
            if (dest == null) return;
            for (int i = 0; i < childZones.Count; i++)
            {
                AnatomyZoneCollider z = childZones[i];
                if (z != null && z.ParentHitZone == segment && z.TriggerCollider != null)
                {
                    dest.Add(z.TriggerCollider.GetInstanceID());
                }
            }
        }

        public void DisableSegmentZones(HitZone segment)
        {
            if (segment == null) return;
            for (int i = 0; i < childZones.Count; i++)
            {
                AnatomyZoneCollider z = childZones[i];
                if (z != null && z.ParentHitZone == segment && z.TriggerCollider != null)
                {
                    z.TriggerCollider.enabled = false;
                }
            }
        }

        public void BuildFor(RagdollBody rag, ArenaTarget target)
        {
            if (built || rag == null) return;
            built = true;
            boundTarget = target;
            AnatomyZoneCollider.EnsureLayerIsolation();

            // 1. HEAD: Brain, Skull Cranium, Eyes, Jaw/Mandible, Cervical Spine
            if (rag.Head != null)
            {
                AddSphere(rag.Head, target, "Anat_Brain", new Vector3(0f, 0.048f, -0.012f), 0.076f,
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.Brain), AnatomicalOrgan.Brain, BoneFractureFlags.None, isVessel: false, side: -1);
                AddSphere(rag.Head, target, "Anat_Skull", new Vector3(0f, 0.052f, -0.010f), 0.088f,
                    AnatomyTissueModel.ForBone(BoneFractureFlags.SkullCranium), AnatomicalOrgan.None, BoneFractureFlags.SkullCranium, isVessel: false, side: -1);
                AddBox(rag.Head, target, "Anat_Eyes", new Vector3(0f, 0.018f, 0.082f), new Vector3(0.125f, 0.046f, 0.056f),
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.Eyes), AnatomicalOrgan.Eyes, BoneFractureFlags.None, isVessel: false, side: -1);
                AddBox(rag.Head, target, "Anat_Jaw", new Vector3(0f, -0.052f, 0.068f), new Vector3(0.115f, 0.072f, 0.095f),
                    AnatomyTissueModel.ForBone(BoneFractureFlags.JawMandible), AnatomicalOrgan.Jaw, BoneFractureFlags.JawMandible, isVessel: false, side: -1);
                AddCapsuleY(rag.Head, target, "Anat_CervicalHead", new Vector3(0f, -0.080f, -0.035f), 0.026f, 0.070f,
                    AnatomyTissueModel.ForBone(BoneFractureFlags.CervicalVertebrae), AnatomicalOrgan.CervicalSpine, BoneFractureFlags.CervicalVertebrae, isVessel: false, side: -1);
            }

            // 2. CHEST: Trachea, Carotids, Subclavian arteries, Clavicles, Heart, Aorta, Vena Cava, Lungs, Diaphragm, Thoracic Spine, Scapulae, Sternum/Ribs, Liver, Spleen
            if (rag.Chest != null)
            {
                AddCapsuleY(rag.Chest, target, "Anat_Trachea", new Vector3(0f, 0.212f, 0.026f), 0.026f, 0.175f,
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.Trachea), AnatomicalOrgan.Trachea, BoneFractureFlags.None, isVessel: false, side: -1);
                AddCapsuleY(rag.Chest, target, "Anat_CarotidL", new Vector3(-0.036f, 0.232f, 0.018f), 0.026f, 0.145f,
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.CarotidArtery), AnatomicalOrgan.CarotidArtery, BoneFractureFlags.None, isVessel: true, side: 0);
                AddCapsuleY(rag.Chest, target, "Anat_CarotidR", new Vector3(0.036f, 0.232f, 0.018f), 0.026f, 0.145f,
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.CarotidArtery), AnatomicalOrgan.CarotidArtery, BoneFractureFlags.None, isVessel: true, side: 1);

                // Subclavian arteries & Clavicles (horizontal along X axis!)
                AddCapsuleAxis(rag.Chest, target, "Anat_SubclavianL", new Vector3(-0.100f, 0.135f, 0.014f), 0.024f, 0.155f, 0,
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.SubclavianArtery), AnatomicalOrgan.SubclavianArtery, BoneFractureFlags.None, isVessel: true, side: 0);
                AddCapsuleAxis(rag.Chest, target, "Anat_SubclavianR", new Vector3(0.100f, 0.135f, 0.014f), 0.024f, 0.155f, 0,
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.SubclavianArtery), AnatomicalOrgan.SubclavianArtery, BoneFractureFlags.None, isVessel: true, side: 1);
                AddCapsuleAxis(rag.Chest, target, "Anat_ClavicleL", new Vector3(-0.105f, 0.150f, 0.032f), 0.026f, 0.160f, 0,
                    AnatomyTissueModel.ForBone(BoneFractureFlags.LeftShoulderClavicle), AnatomicalOrgan.ArmShoulderBone, BoneFractureFlags.LeftShoulderClavicle, isVessel: false, side: 0);
                AddCapsuleAxis(rag.Chest, target, "Anat_ClavicleR", new Vector3(0.105f, 0.150f, 0.032f), 0.026f, 0.160f, 0,
                    AnatomyTissueModel.ForBone(BoneFractureFlags.RightShoulderClavicle), AnatomicalOrgan.ArmShoulderBone, BoneFractureFlags.RightShoulderClavicle, isVessel: false, side: 1);

                AddSphere(rag.Chest, target, "Anat_Heart", new Vector3(-0.035f, -0.005f, 0.045f), 0.060f,
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.Heart), AnatomicalOrgan.Heart, BoneFractureFlags.None, isVessel: false, side: -1);
                AddCapsuleY(rag.Chest, target, "Anat_Aorta", new Vector3(-0.012f, -0.058f, -0.052f), 0.028f, 0.245f,
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.Aorta), AnatomicalOrgan.Aorta, BoneFractureFlags.None, isVessel: true, side: -1);
                AddCapsuleY(rag.Chest, target, "Anat_VenaCava", new Vector3(0.024f, -0.045f, -0.038f), 0.026f, 0.255f,
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.VenaCava), AnatomicalOrgan.VenaCava, BoneFractureFlags.None, isVessel: true, side: -1);

                AddBox(rag.Chest, target, "Anat_LungL", new Vector3(-0.100f, 0.035f, -0.010f), new Vector3(0.135f, 0.235f, 0.165f),
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.LeftLung), AnatomicalOrgan.LeftLung, BoneFractureFlags.None, isVessel: false, side: 0);
                AddBox(rag.Chest, target, "Anat_LungR", new Vector3(0.100f, 0.035f, -0.010f), new Vector3(0.140f, 0.240f, 0.165f),
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.RightLung), AnatomicalOrgan.RightLung, BoneFractureFlags.None, isVessel: false, side: 1);
                AddBox(rag.Chest, target, "Anat_Diaphragm", new Vector3(0f, -0.105f, 0.005f), new Vector3(0.285f, 0.044f, 0.165f),
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.Diaphragm), AnatomicalOrgan.Diaphragm, BoneFractureFlags.None, isVessel: false, side: -1);

                AddCapsuleY(rag.Chest, target, "Anat_ThoracicSpine", new Vector3(0f, -0.015f, -0.098f), 0.030f, 0.350f,
                    AnatomyTissueModel.ForBone(BoneFractureFlags.ThoracicVertebrae), AnatomicalOrgan.ThoracicSpine, BoneFractureFlags.ThoracicVertebrae, isVessel: false, side: -1);
                AddBox(rag.Chest, target, "Anat_ScapulaL", new Vector3(-0.105f, 0.065f, -0.095f), new Vector3(0.095f, 0.150f, 0.038f),
                    AnatomyTissueModel.ForBone(BoneFractureFlags.Scapula), AnatomicalOrgan.None, BoneFractureFlags.Scapula, isVessel: false, side: 0);
                AddBox(rag.Chest, target, "Anat_ScapulaR", new Vector3(0.105f, 0.065f, -0.095f), new Vector3(0.095f, 0.150f, 0.038f),
                    AnatomyTissueModel.ForBone(BoneFractureFlags.Scapula), AnatomicalOrgan.None, BoneFractureFlags.Scapula, isVessel: false, side: 1);
                AddBox(rag.Chest, target, "Anat_SternumRibs", new Vector3(0f, 0.020f, 0.088f), new Vector3(0.240f, 0.210f, 0.048f),
                    AnatomyTissueModel.ForBone(BoneFractureFlags.RibCageSternum), AnatomicalOrgan.None, BoneFractureFlags.RibCageSternum, isVessel: false, side: -1);
                AddBox(rag.Chest, target, "Anat_Liver", new Vector3(0.075f, -0.155f, 0.022f), new Vector3(0.160f, 0.095f, 0.140f),
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.Liver), AnatomicalOrgan.Liver, BoneFractureFlags.None, isVessel: false, side: 1);
                AddBox(rag.Chest, target, "Anat_Spleen", new Vector3(-0.105f, -0.150f, -0.010f), new Vector3(0.092f, 0.082f, 0.098f),
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.Spleen), AnatomicalOrgan.Spleen, BoneFractureFlags.None, isVessel: false, side: 0);
            }

            // 3. PELVIS: Kidneys (L/R), Gut, Abdominal Aorta, Iliac Arteries (L/R), Lumbar Spine, Pelvic Girdle
            if (rag.Pelvis != null)
            {
                AddBox(rag.Pelvis, target, "Anat_KidneyL", new Vector3(-0.078f, 0.085f, -0.058f), new Vector3(0.068f, 0.100f, 0.062f),
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.Kidneys), AnatomicalOrgan.Kidneys, BoneFractureFlags.None, isVessel: false, side: 0);
                AddBox(rag.Pelvis, target, "Anat_KidneyR", new Vector3(0.078f, 0.085f, -0.058f), new Vector3(0.068f, 0.100f, 0.062f),
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.Kidneys), AnatomicalOrgan.Kidneys, BoneFractureFlags.None, isVessel: false, side: 1);
                AddBox(rag.Pelvis, target, "Anat_Gut", new Vector3(0f, 0.020f, 0.040f), new Vector3(0.240f, 0.175f, 0.145f),
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.StomachGut), AnatomicalOrgan.StomachGut, BoneFractureFlags.None, isVessel: false, side: -1);
                AddCapsuleY(rag.Pelvis, target, "Anat_AbdominalAorta", new Vector3(0f, 0.040f, -0.056f), 0.026f, 0.190f,
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.Aorta), AnatomicalOrgan.Aorta, BoneFractureFlags.None, isVessel: true, side: -1);
                AddCapsuleY(rag.Pelvis, target, "Anat_IliacL", new Vector3(-0.058f, -0.020f, 0.004f), 0.026f, 0.150f,
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.IliacArtery), AnatomicalOrgan.IliacArtery, BoneFractureFlags.None, isVessel: true, side: 0);
                AddCapsuleY(rag.Pelvis, target, "Anat_IliacR", new Vector3(0.058f, -0.020f, 0.004f), 0.026f, 0.150f,
                    AnatomyTissueModel.ForOrgan(AnatomicalOrgan.IliacArtery), AnatomicalOrgan.IliacArtery, BoneFractureFlags.None, isVessel: true, side: 1);
                AddCapsuleY(rag.Pelvis, target, "Anat_LumbarSpine", new Vector3(0f, 0.018f, -0.094f), 0.030f, 0.255f,
                    AnatomyTissueModel.ForBone(BoneFractureFlags.LumbarVertebrae), AnatomicalOrgan.LumbarSpine, BoneFractureFlags.LumbarVertebrae, isVessel: false, side: -1);
                AddBox(rag.Pelvis, target, "Anat_PelvisBone", new Vector3(0f, -0.078f, 0f), new Vector3(0.295f, 0.115f, 0.175f),
                    AnatomyTissueModel.ForBone(BoneFractureFlags.PelvicGirdle), AnatomicalOrgan.PelvisBone, BoneFractureFlags.PelvicGirdle, isVessel: false, side: -1);
            }

            // 4. THIGHS (0=Left, 1=Right): Thickened Femoral Artery, Femur Shaft, Knee Joint
            if (rag.Thighs != null)
            {
                for (int s = 0; s < rag.Thighs.Length && s < 2; s++)
                {
                    HitZone th = rag.Thighs[s];
                    if (th == null) continue;
                    float inner = (s == 0) ? 1f : -1f;
                    BoneFractureFlags femurFlag = s == 0 ? BoneFractureFlags.LeftFemurShaft : BoneFractureFlags.RightFemurShaft;
                    BoneFractureFlags kneeFlag = s == 0 ? BoneFractureFlags.LeftKneeJoint : BoneFractureFlags.RightKneeJoint;

                    AddCapsuleY(th, target, s == 0 ? "Anat_FemoralL" : "Anat_FemoralR",
                        new Vector3(inner * 0.022f, 0.035f, 0.014f), 0.032f, 0.340f,
                        AnatomyTissueModel.ForOrgan(AnatomicalOrgan.FemoralArtery), AnatomicalOrgan.FemoralArtery, BoneFractureFlags.None, isVessel: true, side: s);
                    AddCapsuleY(th, target, s == 0 ? "Anat_FemurL" : "Anat_FemurR",
                        new Vector3(0f, 0.040f, 0f), 0.034f, 0.360f,
                        AnatomyTissueModel.ForBone(femurFlag), AnatomicalOrgan.FemurOrKnee, femurFlag, isVessel: false, side: s);
                    AddSphere(th, target, s == 0 ? "Anat_KneeL" : "Anat_KneeR",
                        new Vector3(0f, -0.195f, 0.012f), 0.064f,
                        AnatomyTissueModel.ForBone(kneeFlag), AnatomicalOrgan.FemurOrKnee, kneeFlag, isVessel: false, side: s);
                }
            }

            // 5. SHINS: Popliteal Artery (behind knee), Tibia Shaft, Ankle Joint
            if (rag.Shins != null)
            {
                for (int s = 0; s < rag.Shins.Length && s < 2; s++)
                {
                    HitZone sh = rag.Shins[s];
                    if (sh == null) continue;
                    BoneFractureFlags tibiaFlag = s == 0 ? BoneFractureFlags.LeftTibiaShin : BoneFractureFlags.RightTibiaShin;
                    BoneFractureFlags ankleFlag = s == 0 ? BoneFractureFlags.LeftAnkleJoint : BoneFractureFlags.RightAnkleJoint;
                    AddCapsuleY(sh, target, s == 0 ? "Anat_PoplitealL" : "Anat_PoplitealR",
                        new Vector3(0f, 0.165f, -0.028f), 0.026f, 0.175f,
                        AnatomyTissueModel.ForOrgan(AnatomicalOrgan.PoplitealArtery), AnatomicalOrgan.PoplitealArtery, BoneFractureFlags.None, isVessel: true, side: s);
                    AddCapsuleY(sh, target, s == 0 ? "Anat_TibiaL" : "Anat_TibiaR",
                        new Vector3(0f, -0.040f, 0.002f), 0.030f, 0.330f,
                        AnatomyTissueModel.ForBone(tibiaFlag), AnatomicalOrgan.FemurOrKnee, tibiaFlag, isVessel: false, side: s);
                    AddSphere(sh, target, s == 0 ? "Anat_AnkleL" : "Anat_AnkleR",
                        new Vector3(0f, -0.205f, 0.004f), 0.048f,
                        AnatomyTissueModel.ForBone(ankleFlag), AnatomicalOrgan.FemurOrKnee, ankleFlag, isVessel: false, side: s);
                }
            }

            // 6. UPPER ARMS: Thickened Brachial Artery, Humerus Bone, Elbow Joint
            if (rag.UpperArms != null)
            {
                for (int s = 0; s < rag.UpperArms.Length && s < 2; s++)
                {
                    HitZone ua = rag.UpperArms[s];
                    if (ua == null) continue;
                    float inner = (s == 0) ? 1f : -1f;
                    BoneFractureFlags armFlag = s == 0 ? BoneFractureFlags.LeftHumerusForearm : BoneFractureFlags.RightHumerusForearm;
                    BoneFractureFlags elbowFlag = s == 0 ? BoneFractureFlags.LeftElbowJoint : BoneFractureFlags.RightElbowJoint;
                    AddCapsuleY(ua, target, s == 0 ? "Anat_BrachialL" : "Anat_BrachialR",
                        new Vector3(inner * 0.018f, 0f, 0.008f), 0.026f, 0.310f,
                        AnatomyTissueModel.ForOrgan(AnatomicalOrgan.BrachialArtery), AnatomicalOrgan.BrachialArtery, BoneFractureFlags.None, isVessel: true, side: s);
                    AddCapsuleY(ua, target, s == 0 ? "Anat_HumerusL" : "Anat_HumerusR",
                        new Vector3(0f, 0.010f, 0f), 0.029f, 0.310f,
                        AnatomyTissueModel.ForBone(armFlag), AnatomicalOrgan.ArmShoulderBone, armFlag, isVessel: false, side: s);
                    AddSphere(ua, target, s == 0 ? "Anat_ElbowL" : "Anat_ElbowR",
                        new Vector3(0f, -0.165f, 0f), 0.046f,
                        AnatomyTissueModel.ForBone(elbowFlag), AnatomicalOrgan.ArmShoulderBone, elbowFlag, isVessel: false, side: s);
                }
            }

            // 7. FOREARMS: Thickened Radial Artery + Radius/Ulna Bone
            if (rag.Forearms != null)
            {
                for (int s = 0; s < rag.Forearms.Length && s < 2; s++)
                {
                    HitZone fa = rag.Forearms[s];
                    if (fa == null) continue;
                    BoneFractureFlags armFlag = s == 0 ? BoneFractureFlags.LeftHumerusForearm : BoneFractureFlags.RightHumerusForearm;
                    AddCapsuleY(fa, target, s == 0 ? "Anat_RadialL" : "Anat_RadialR",
                        new Vector3(0f, -0.020f, 0.022f), 0.023f, 0.280f,
                        AnatomyTissueModel.ForOrgan(AnatomicalOrgan.RadialArtery), AnatomicalOrgan.RadialArtery, BoneFractureFlags.None, isVessel: true, side: s);
                    AddCapsuleY(fa, target, s == 0 ? "Anat_ForearmBoneL" : "Anat_ForearmBoneR",
                        new Vector3(0f, 0f, 0f), 0.027f, 0.300f,
                        AnatomyTissueModel.ForBone(armFlag), AnatomicalOrgan.ArmShoulderBone, armFlag, isVessel: false, side: s);
                }
            }
        }

        private GameObject CreateZoneChild(HitZone parentZone, string name, Vector3 localCenter)
        {
            GameObject go = new GameObject(name);
            go.layer = AnatomyZoneCollider.AnatomyLayer;
            go.transform.SetParent(parentZone.transform, false);
            go.transform.localPosition = localCenter;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            return go;
        }

        private void FinishZone(GameObject go, HitZone parentZone, ArenaTarget target, Collider col,
            TissueSpec spec, AnatomicalOrgan organ, BoneFractureFlags bone, bool isVessel, int side)
        {
            col.isTrigger = true;
            AnatomyZoneCollider az = go.AddComponent<AnatomyZoneCollider>();
            az.OwnerTarget = target;
            az.ParentHitZone = parentZone;
            az.ParentRigidbody = parentZone.Body;
            az.TriggerCollider = col;
            az.Spec = spec;
            az.OrganFlag = organ;
            az.BoneFlag = bone;
            az.IsVessel = isVessel;
            az.LimbSide = side;
            az.RegisterCollider();

            childColliders.Add(col);
            childZones.Add(az);
        }

        private void AddSphere(HitZone parent, ArenaTarget target, string name, Vector3 center, float radius,
            TissueSpec spec, AnatomicalOrgan organ, BoneFractureFlags bone, bool isVessel, int side)
        {
            GameObject go = CreateZoneChild(parent, name, center);
            SphereCollider sc = go.AddComponent<SphereCollider>();
            sc.radius = radius;
            FinishZone(go, parent, target, sc, spec, organ, bone, isVessel, side);
        }

        private void AddBox(HitZone parent, ArenaTarget target, string name, Vector3 center, Vector3 size,
            TissueSpec spec, AnatomicalOrgan organ, BoneFractureFlags bone, bool isVessel, int side)
        {
            GameObject go = CreateZoneChild(parent, name, center);
            BoxCollider bc = go.AddComponent<BoxCollider>();
            bc.size = size;
            FinishZone(go, parent, target, bc, spec, organ, bone, isVessel, side);
        }

        private void AddCapsuleY(HitZone parent, ArenaTarget target, string name, Vector3 center, float radius, float height,
            TissueSpec spec, AnatomicalOrgan organ, BoneFractureFlags bone, bool isVessel, int side)
        {
            AddCapsuleAxis(parent, target, name, center, radius, height, 1, spec, organ, bone, isVessel, side);
        }

        private void AddCapsuleAxis(HitZone parent, ArenaTarget target, string name, Vector3 center, float radius, float height, int axis,
            TissueSpec spec, AnatomicalOrgan organ, BoneFractureFlags bone, bool isVessel, int side)
        {
            GameObject go = CreateZoneChild(parent, name, center);
            CapsuleCollider cc = go.AddComponent<CapsuleCollider>();
            cc.radius = radius;
            cc.height = Mathf.Max(height, radius * 2f);
            cc.direction = axis;
            FinishZone(go, parent, target, cc, spec, organ, bone, isVessel, side);
        }
    }
}

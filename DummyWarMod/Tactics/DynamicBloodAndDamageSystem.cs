using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics.TerminalBallistics;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Block 2 Runtime System: Dynamic Blood & Non-Scripted Physical Damage Overhaul.
    /// 1. Pooled expanding clothing blood-soak patches (64 slots, zero-GC) attached to struck HitZones
    ///    that wick organically across uniform fabric while the wound bleeds and freeze when bandaged.
    /// 2. Moving blood drip trail (up to 24 active bleeders) leaving floor blood drops along the path
    ///    of limping/wounded soldiers.
    /// 3. Non-scripted multi-factor physical hit torque & momentum reactions driven by impact vector,
    ///    wound depth (Superficial / Penetrating / SeverePerforating / Catastrophic), soldier velocity,
    ///    balance error, blood loss, and deterministic per-hit jitter.
    /// 4. Progressive deterioration lean & knee-weakness under sustained bleeding/shock.
    /// 5. Asymmetric satellite blood splatters on nearby objects/crates/cover on severe hits.
    /// </summary>
    public sealed class DynamicBloodAndDamageSystem : MonoBehaviour
    {
        public static DynamicBloodAndDamageSystem Instance { get; private set; }

        public const int MaxClothingSoakPatches = 64;
        private const int MaxActiveBleeders = 24;
        private const int EnvRayMask = ~((1 << 2) | (1 << 8) | (1 << AnatomyZoneCollider.AnatomyLayer));

        private sealed class ClothingSoakSlot
        {
            public bool Active;
            public ArenaTarget Target;
            public Transform ParentTf;
            public WoundDepthClass Depth;
            public float BornAt;
            public float BaseBleedRate;
            public bool FrozenByBandage;
            public float LastDiam;
            public GameObject Obj;
            public Transform Tf;
            public MeshRenderer Rend;
            public MaterialPropertyBlock Mpb;
        }

        private sealed class BleederTracker
        {
            public bool Active;
            public int TargetId;
            public ArenaTarget Target;
            public WoundDepthClass WorstDepth;
            public bool HasArterial;
            public int WoundCount;
            public float LastHitAt;
            public float NextDripAt;
            public float WoundSideSigned; // -1 left, +1 right
            public Vector3 LastPos;
        }

        private readonly ClothingSoakSlot[] soakSlots = new ClothingSoakSlot[MaxClothingSoakPatches];
        private int soakCursor;
        private readonly BleederTracker[] bleeders = new BleederTracker[MaxActiveBleeders];
        private readonly Dictionary<int, int> targetToBleederSlot = new Dictionary<int, int>(32);

        private static Texture2D sharedSoakTex;
        private static Material sharedSoakMat;
        private static Mesh sharedQuadMesh;
        private static readonly int PropColor = Shader.PropertyToID("_Color");
        private static readonly RaycastHit[] satRayBuf = new RaycastHit[8];

        private float nextUpdateAt;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            for (int i = 0; i < MaxClothingSoakPatches; i++) soakSlots[i] = new ClothingSoakSlot();
            for (int i = 0; i < MaxActiveBleeders; i++) bleeders[i] = new BleederTracker();
            EnsureSharedAssets();
        }

        private void OnDestroy()
        {
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            ClearAll();
            if (Instance == this)
            {
                Instance = null;
                ReleaseSharedAssets();
            }
        }

        public static void ReleaseSharedAssets()
        {
            if (sharedSoakMat != null)
            {
                Destroy(sharedSoakMat);
                sharedSoakMat = null;
            }
            if (sharedSoakTex != null)
            {
                Destroy(sharedSoakTex);
                sharedSoakTex = null;
            }
            if (sharedQuadMesh != null)
            {
                Destroy(sharedQuadMesh);
                sharedQuadMesh = null;
            }
        }

        private void OnSceneUnloaded(Scene scene)
        {
            ClearAll();
        }

        public void ClearAll()
        {
            for (int i = 0; i < MaxClothingSoakPatches; i++)
            {
                ClothingSoakSlot s = soakSlots[i];
                if (s != null)
                {
                    if (s.Obj != null) Destroy(s.Obj);
                    s.Active = false;
                    s.Target = null;
                    s.ParentTf = null;
                    s.Obj = null;
                    s.Tf = null;
                    s.Rend = null;
                }
            }
            for (int i = 0; i < MaxActiveBleeders; i++)
            {
                bleeders[i].Active = false;
                bleeders[i].Target = null;
            }
            targetToBleederSlot.Clear();
            soakCursor = 0;
        }

        private void Update()
        {
            if (ModConfig.EnableDynamicBloodAndDamage == null || !ModConfig.EnableDynamicBloodAndDamage.Value)
                return;
            if (Time.time < nextUpdateAt) return;
            nextUpdateAt = Time.time + 0.16f; // ~6 Hz lightweight tick

            float now = Time.time;

            // 1. Update expanding clothing soak patches
            for (int i = 0; i < MaxClothingSoakPatches; i++)
            {
                ClothingSoakSlot s = soakSlots[i];
                if (!s.Active) continue;
                if (s.Obj == null || s.ParentTf == null || s.Target == null)
                {
                    s.Active = false;
                    if (s.Obj != null) s.Obj.SetActive(false);
                    continue;
                }

                float age = now - s.BornAt;
                bool isDead = s.Target.DeadFor > 0f || (s.Target.Brain != null && !s.Target.Brain.Alive);
                bool bandaged = s.FrozenByBandage;
                if (!bandaged && s.Target.Brain != null && TacticalCombatManager.Instance != null)
                {
                    SoldierTacticalState st = TacticalCombatManager.Instance.GetState(s.Target.Brain);
                    if (st != null && st.LastMedical.BleedRateMlPerSec < 1.5f && age > 3f)
                        bandaged = true;
                }

                float bleedNow = isDead ? s.BaseBleedRate * 0.25f : s.BaseBleedRate;
                float diam = DynamicBloodDamageModel.ComputeClothingSoakDiameterM(s.Depth, age, bleedNow, bandaged);
                if (Mathf.Abs(diam - s.LastDiam) > 0.002f)
                {
                    s.LastDiam = diam;
                    s.Tf.localScale = new Vector3(diam, diam, 1f);
                }

                // Subtle blood oxidation darkening over 25s
                if (s.Rend != null && s.Mpb != null)
                {
                    float dry = Mathf.Clamp01(age / 26f);
                    Color c = Color.Lerp(
                        new Color(0.46f, 0.025f, 0.025f, 0.86f),
                        new Color(0.18f, 0.012f, 0.014f, 0.80f),
                        dry);
                    s.Mpb.SetColor(PropColor, c);
                    s.Rend.SetPropertyBlock(s.Mpb);
                }
            }

            // 2. Update active bleeders: floor drip trail while moving & progressive deterioration
            for (int i = 0; i < MaxActiveBleeders; i++)
            {
                BleederTracker b = bleeders[i];
                if (!b.Active) continue;
                if (b.Target == null || b.Target.DeadFor > 0f || (b.Target.Brain != null && !b.Target.Brain.Alive) || b.Target.Body == null || b.Target.Body.Pelvis == null)
                {
                    targetToBleederSlot.Remove(b.TargetId);
                    b.Active = false;
                    b.Target = null;
                    continue;
                }

                float bloodLoss = 0f;
                float shock = 0f;
                float openBleedMl = 8f;
                if (b.Target.Brain != null && TacticalCombatManager.Instance != null)
                {
                    SoldierTacticalState st = TacticalCombatManager.Instance.GetState(b.Target.Brain);
                    if (st != null)
                    {
                        bloodLoss = Mathf.Clamp01(st.Medical.BloodLostMl / 2200f);
                        shock = Mathf.Clamp01(st.Medical.Shock);
                        openBleedMl = st.LastMedical.BleedRateMlPerSec;
                    }
                }
                else
                {
                    bloodLoss = Mathf.Clamp01(b.Target.Brain != null ? b.Target.Brain.Severity : 0.2f);
                }

                var bleedSnap = DynamicBloodDamageModel.EvaluateDynamicBleed(
                    b.WorstDepth, b.HasArterial, bloodLoss, shock, now, isDead: false, bandaged: openBleedMl < 1.5f);

                Vector3 curPos = b.Target.Body.Pelvis.transform.position;
                float speed = Vector3.Distance(curPos, b.LastPos) / 0.16f;
                b.LastPos = curPos;

                // Moving drip trail on floor
                float dripInterval = DynamicBloodDamageModel.ComputeDripTrailIntervalSec(bleedSnap.InstantRate, speed, bloodLoss);
                if (dripInterval > 0f && now >= b.NextDripAt && speed > 0.35f)
                {
                    b.NextDripAt = now + dripInterval;
                    DropFloorBloodDrip(curPos, bleedSnap.IsArterial);
                }

                // Progressive deterioration gentle posture lean toward wounded side
                var det = DynamicBloodDamageModel.EvaluateDeterioration(bloodLoss, shock, b.WoundCount, now - b.LastHitAt);
                if (det.Stage >= DeteriorationStage.Weakening && b.Target.IsGrounded && !b.Target.Prone && b.Target.Body.Chest != null)
                {
                    Rigidbody chest = b.Target.Body.Chest.Body;
                    if (chest != null && !chest.isKinematic)
                    {
                        // Gentle physical lean torque (capped strictly so it never destabilizes RagdollPhysicsOverhaul)
                        Vector3 leanAxis = chest.transform.forward * (-b.WoundSideSigned * det.PostureLeanFactor * 1.15f)
                                         + chest.transform.right * (det.PostureLeanFactor * 0.75f);
                        chest.AddTorque(leanAxis, ForceMode.Acceleration);
                    }
                }
            }
        }

        public void OnBulletHit(ArenaTarget target, HitZone zone, Vector3 point, Vector3 direction, float energy, bool armorStopped)
        {
            if (ModConfig.EnableDynamicBloodAndDamage == null || !ModConfig.EnableDynamicBloodAndDamage.Value)
                return;
            if (target == null || target.Body == null || zone == null) return;
            if (PlayerSandboxController.IsProtectedPlayer(target)) return;

            Vector3 dir = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.forward;
            Vector3 toCenter = zone.transform.position - point;
            Vector3 approxOutNormal = toCenter.sqrMagnitude > 1e-5f ? (-toCenter.normalized) : (-dir);
            float incidenceAbsDot = Mathf.Abs(Vector3.Dot(dir, approxOutNormal));

            bool hitVessel = (target.LastOrgans & Organ.Artery) != 0;
            bool hitVital = (target.LastOrgans & (Organ.Heart | Organ.LeftLung | Organ.RightLung | Organ.Liver | Organ.Brain)) != 0;
            bool boneBroken = energy >= 1.1f;
            bool exited = energy >= 0.95f && !armorStopped;

            WoundDepthClass depth = DynamicBloodDamageModel.ClassifyWoundDepth(
                energy, incidenceAbsDot, exited, hitVessel, hitVital, boneBroken, armorStopped);

            // Determine hit side (-1 left, 0 center, +1 right) and normalized height
            Rigidbody chestRb = target.Body.Chest != null ? target.Body.Chest.Body : null;
            Transform refTf = chestRb != null ? chestRb.transform : target.transform;
            Vector3 localPt = refTf.InverseTransformPoint(point);
            float hitSide = Mathf.Clamp(localPt.x * 4.5f, -1f, 1f);
            float hitHeight = RegionHeight01(zone.Region);

            Vector3 vel = chestRb != null ? chestRb.velocity : Vector3.zero;
            float speed = vel.magnitude;
            float moveDotShot = speed > 0.1f ? Vector3.Dot(vel / speed, dir) : 0f;

            float bloodLoss = target.Brain != null ? Mathf.Clamp01(target.Brain.Severity) : 0f;
            int targetId = target.GetInstanceID();
            BleederTracker bt = GetOrAssignBleeder(target, targetId);
            int priorWounds = bt != null ? bt.WoundCount : 0;

            int seed = targetId ^ Mathf.RoundToInt(point.x * 131f) ^ Mathf.RoundToInt(point.y * 257f) ^ (Time.frameCount * 17);
            NonScriptedReactionResult rx = DynamicBloodDamageModel.ComputeNonScriptedReaction(
                depth, energy, incidenceAbsDot, hitSide, hitHeight, speed, moveDotShot,
                target.BalanceError, bloodLoss, priorWounds, seed);

            // 1. Apply non-scripted physical spin/pitch/roll torque to struck body part (bounded & natural)
            Rigidbody struckRb = zone.GetComponentInParent<Rigidbody>();
            if (struckRb != null && !struckRb.isKinematic && depth >= WoundDepthClass.Superficial)
            {
                Vector3 torque = refTf.up * rx.TorqueSpinYaw
                               + refTf.right * rx.TorquePitch
                               + refTf.forward * rx.TorqueRoll;
                struckRb.AddTorque(torque, ForceMode.VelocityChange);
            }

            // 2. Spawn expanding clothing blood soak patch (skip for pure armor stops)
            if (!armorStopped && !TestLab.TestLabConfig.IsHeadless)
            {
                SpawnClothingSoakPatch(target, zone, point, approxOutNormal, depth, hitVessel ? 0.95f : 0.45f, seed);
            }

            // 3. Update active bleeder tracker for moving drip trail & progressive deterioration
            if (!armorStopped && bt != null)
            {
                bt.WoundCount++;
                if (depth > bt.WorstDepth) bt.WorstDepth = depth;
                if (hitVessel) bt.HasArterial = true;
                bt.LastHitAt = Time.time;
                bt.WoundSideSigned = Mathf.Abs(hitSide) > 0.15f ? Mathf.Sign(hitSide) : bt.WoundSideSigned;
            }

            // 4. Asymmetric satellite splatter rays onto nearby objects/cover on severe/catastrophic hits
            if (!armorStopped && rx.ExtraSatelliteRays > 0 && WallBloodDecalPool.Instance != null)
            {
                Vector3 upBasis = Mathf.Abs(dir.y) > 0.9f ? Vector3.right : Vector3.up;
                Vector3 rightBasis = Vector3.Cross(upBasis, dir).normalized;
                Vector3 perpUp = Vector3.Cross(dir, rightBasis).normalized;

                for (int r = 0; r < rx.ExtraSatelliteRays; r++)
                {
                    float a1 = DynamicBloodDamageModel.HashSigned(seed, 10 + r) * (rx.SprayConeAngleDeg * 0.0174533f);
                    float a2 = DynamicBloodDamageModel.HashSigned(seed, 20 + r) * (rx.SprayConeAngleDeg * 0.0174533f);
                    Vector3 rayDir = (dir + rightBasis * Mathf.Tan(a1) + perpUp * Mathf.Tan(a2)).normalized;
                    int hits = Physics.RaycastNonAlloc(point + rayDir * 0.08f, rayDir, satRayBuf, 2.3f, EnvRayMask, QueryTriggerInteraction.Ignore);
                    for (int h = 0; h < hits; h++)
                    {
                        RaycastHit rh = satRayBuf[h];
                        if (rh.collider == null || rh.collider.GetComponentInParent<ArenaTarget>() != null) continue;
                        WallBloodDecalPool.Instance.SpawnDirectSurfaceSplatter(rh.point, rh.normal, rayDir, hitVessel, depth == WoundDepthClass.Catastrophic);
                        break;
                    }
                }
            }
        }

        private BleederTracker GetOrAssignBleeder(ArenaTarget target, int targetId)
        {
            if (targetToBleederSlot.TryGetValue(targetId, out int idx))
                return bleeders[idx];

            int freeIdx = -1;
            float oldestTime = float.MaxValue;
            int oldestIdx = 0;
            for (int i = 0; i < MaxActiveBleeders; i++)
            {
                if (!bleeders[i].Active) { freeIdx = i; break; }
                if (bleeders[i].LastHitAt < oldestTime) { oldestTime = bleeders[i].LastHitAt; oldestIdx = i; }
            }

            int useIdx = freeIdx >= 0 ? freeIdx : oldestIdx;
            if (bleeders[useIdx].Active)
                targetToBleederSlot.Remove(bleeders[useIdx].TargetId);

            BleederTracker bt = bleeders[useIdx];
            bt.Active = true;
            bt.TargetId = targetId;
            bt.Target = target;
            bt.WorstDepth = WoundDepthClass.Superficial;
            bt.HasArterial = false;
            bt.WoundCount = 0;
            bt.LastHitAt = Time.time;
            bt.NextDripAt = Time.time + 0.6f;
            bt.WoundSideSigned = 1f;
            bt.LastPos = target.Body.Pelvis != null ? target.Body.Pelvis.transform.position : target.transform.position;
            targetToBleederSlot[targetId] = useIdx;
            return bt;
        }

        private void SpawnClothingSoakPatch(ArenaTarget target, HitZone zone, Vector3 worldPt, Vector3 outwardNormal, WoundDepthClass depth, float bleedRate, int seed)
        {
            if (sharedSoakMat == null || sharedQuadMesh == null) return;

            ClothingSoakSlot slot = soakSlots[soakCursor];
            soakCursor = (soakCursor + 1) % MaxClothingSoakPatches;

            if (slot.Obj == null)
            {
                slot.Obj = new GameObject("BloodSoakPatch");
                MeshFilter mf = slot.Obj.AddComponent<MeshFilter>();
                mf.sharedMesh = sharedQuadMesh;
                slot.Rend = slot.Obj.AddComponent<MeshRenderer>();
                slot.Rend.sharedMaterial = sharedSoakMat;
                slot.Rend.shadowCastingMode = ShadowCastingMode.Off;
                slot.Rend.receiveShadows = false;
                slot.Tf = slot.Obj.transform;
                slot.Mpb = new MaterialPropertyBlock();
            }

            slot.Active = true;
            slot.Target = target;
            slot.ParentTf = zone.transform;
            slot.Depth = depth;
            slot.BornAt = Time.time;
            slot.BaseBleedRate = bleedRate;
            slot.FrozenByBandage = false;

            float startDiam = DynamicBloodDamageModel.ComputeClothingSoakDiameterM(depth, 0f, bleedRate, false);
            slot.LastDiam = startDiam;

            slot.Tf.SetParent(zone.transform, worldPositionStays: false);
            Vector3 localPos = zone.transform.InverseTransformPoint(worldPt + outwardNormal * 0.009f);
            Vector3 localNrm = zone.transform.InverseTransformDirection(outwardNormal).normalized;
            if (localNrm.sqrMagnitude < 0.01f) localNrm = Vector3.forward;

            slot.Tf.localPosition = localPos;
            float rollDeg = DynamicBloodDamageModel.HashSigned(seed, 31) * 180f;
            slot.Tf.localRotation = ModCameraUtil.SafeLookRotation(-localNrm) * Quaternion.Euler(0f, 0f, rollDeg);
            slot.Tf.localScale = new Vector3(startDiam, startDiam, 1f);
            slot.Obj.SetActive(true);
        }

        private static void DropFloorBloodDrip(Vector3 bodyPos, bool arterial)
        {
            if (WallBloodDecalPool.Instance == null) return;
            if (Physics.Raycast(bodyPos + Vector3.up * 0.25f, Vector3.down, out RaycastHit hit, 2.2f, EnvRayMask, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider != null && hit.collider.GetComponentInParent<ArenaTarget>() == null)
                {
                    WallBloodDecalPool.Instance.SpawnDirectSurfaceSplatter(hit.point, hit.normal, Vector3.down, arterial, heavy: false);
                }
            }
        }

        private static float RegionHeight01(BodyRegion r)
        {
            switch (r)
            {
                case BodyRegion.Head: return 0.96f;
                case BodyRegion.Chest: return 0.76f;
                case BodyRegion.UpperArm: return 0.74f;
                case BodyRegion.Forearm: return 0.62f;
                case BodyRegion.Hand: return 0.52f;
                case BodyRegion.Pelvis: return 0.50f;
                case BodyRegion.Thigh: return 0.36f;
                case BodyRegion.Shin: return 0.18f;
                case BodyRegion.Foot: return 0.04f;
                default: return 0.55f;
            }
        }

        private static void EnsureSharedAssets()
        {
            if (sharedQuadMesh == null)
            {
                sharedQuadMesh = new Mesh { name = "BloodSoakQuad" };
                sharedQuadMesh.vertices = new[]
                {
                    new Vector3(-0.5f, -0.5f, 0f),
                    new Vector3( 0.5f, -0.5f, 0f),
                    new Vector3( 0.5f,  0.5f, 0f),
                    new Vector3(-0.5f,  0.5f, 0f)
                };
                sharedQuadMesh.uv = new[]
                {
                    new Vector2(0f, 0f),
                    new Vector2(1f, 0f),
                    new Vector2(1f, 1f),
                    new Vector2(0f, 1f)
                };
                sharedQuadMesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
                sharedQuadMesh.RecalculateNormals();
            }

            if (sharedSoakTex == null)
            {
                const int S = 64;
                sharedSoakTex = new Texture2D(S, S, TextureFormat.RGBA32, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                Color32[] px = new Color32[S * S];
                float half = S * 0.5f;
                for (int y = 0; y < S; y++)
                {
                    float dy = (y + 0.5f - half) / half;
                    for (int x = 0; x < S; x++)
                    {
                        float dx = (x + 0.5f - half) / half;
                        float r = Mathf.Sqrt(dx * dx + dy * dy);
                        float ang = Mathf.Atan2(dy, dx);
                        // Organic irregular cloth-wicking edge (5-lobe harmonic perturbation)
                        float edge = 0.78f + 0.12f * Mathf.Sin(ang * 3f + 0.7f) + 0.08f * Mathf.Cos(ang * 5f - 1.2f);
                        float alpha = Mathf.Clamp01((edge - r) * 3.8f);
                        float coreDark = Mathf.Clamp01(1f - r * 0.9f);
                        float shade = Mathf.Lerp(0.88f, 0.42f, coreDark);
                        px[y * S + x] = new Color(shade, shade * 0.28f, shade * 0.28f, alpha * 0.92f);
                    }
                }
                sharedSoakTex.SetPixels32(px);
                sharedSoakTex.Apply(false, false);
            }

            if (sharedSoakMat == null)
            {
                Shader sh = Shader.Find("Sprites/Default");
                if (sh == null) sh = Shader.Find("UI/Default");
                if (sh != null)
                {
                    sharedSoakMat = new Material(sh)
                    {
                        mainTexture = sharedSoakTex,
                        color = new Color(0.45f, 0.025f, 0.025f, 0.85f),
                        renderQueue = 3010,
                        hideFlags = HideFlags.HideAndDontSave
                    };
                }
            }
        }

        // =========================================================================
        //  HARMONY PATCH: Hook ArenaTarget.Hit for Dynamic Blood & Non-Scripted Physics
        // =========================================================================
        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Hit))]
        private static class Patch_ArenaTarget_Hit_DynamicBlood
        {
            private static void Postfix(ArenaTarget __instance, HitZone zone, Vector3 point, Vector3 direction, float energy)
            {
                if (Instance == null) return;
                try
                {
                    bool armorStopped = energy < 0.28f && (zone != null && (zone.Region == BodyRegion.Chest || zone.Region == BodyRegion.Head));
                    Instance.OnBulletHit(__instance, zone, point, direction, energy, armorStopped);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("DynamicBloodAndDamageSystem.OnBulletHit", ex);
                }
            }
        }
    }
}

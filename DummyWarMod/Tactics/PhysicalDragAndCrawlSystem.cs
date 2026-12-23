using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Optimization;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics.TerminalBallistics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Runtime system for physical body/wounded dragging (Hold Y -> Drag) and
    /// rhythmic arm-pull wounded crawling with smeared blood trails.
    /// </summary>
    public sealed class PhysicalDragAndCrawlSystem : MonoBehaviour
    {
        public static PhysicalDragAndCrawlSystem Instance { get; private set; }

        private const int MaxActiveCrawlers = 12;

        private ArenaTarget draggedTarget;
        private Rigidbody draggedBody;
        private float dragStartedAt;

        private readonly Dictionary<int, float> lastSmearByTargetId = new Dictionary<int, float>(32);
        private float nextCrawlTickAt;

        public bool IsDragging => draggedTarget != null && draggedBody != null;
        public ArenaTarget DraggedTarget => draggedTarget;
        public float CurrentDragStaminaDrainPerSec => lastDragDrainPerSec;
        public float CarrierDragFatigue01 => carrierDragFatigue01;
        private float carrierDragFatigue01;
        private float lastDragDrainPerSec;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
                ClearAll();
        }

        public void ClearAll()
        {
            draggedTarget = null;
            draggedBody = null;
            dragStartedAt = 0f;
            carrierDragFatigue01 = 0f;
            lastDragDrainPerSec = 0f;
            nextCrawlTickAt = 0f;
            lastSmearByTargetId.Clear();
        }

        public bool ToggleDrag(ArenaTarget target)
        {
            if (IsDragging)
            {
                ReleaseDrag();
                return false;
            }

            if (target == null || target.Body == null) return false;
            Rigidbody rb = target.Body.Chest != null ? target.Body.Chest.Body : (target.Body.Pelvis != null ? target.Body.Pelvis.Body : null);
            if (rb == null || rb.isKinematic) return false;

            draggedTarget = target;
            draggedBody = rb;
            dragStartedAt = Time.time;

            if (BattleDirector.Instance != null)
            {
                BattleDirector.Instance.Notice?.Invoke("Вы схватили бойца — тащите в укрытие (Y чтобы отпустить)");
            }
            return true;
        }

        public void ReleaseDrag()
        {
            bool wasDragging = IsDragging;
            bool hadRef = !ReferenceEquals(draggedTarget, null) || !ReferenceEquals(draggedBody, null);
            if (!wasDragging && !hadRef) return;
            draggedTarget = null;
            draggedBody = null;
            lastDragDrainPerSec = 0f;
            if (wasDragging && BattleDirector.Instance != null)
            {
                BattleDirector.Instance.Notice?.Invoke("Вы отпустили бойца");
            }
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool IsFiniteVec(Vector3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

        private void FixedUpdate()
        {
            if (!IsFinite(carrierDragFatigue01)) carrierDragFatigue01 = 0f;
            if (!IsDragging && carrierDragFatigue01 > 0f)
            {
                float dt = Time.fixedDeltaTime;
                if (IsFinite(dt) && dt > 0f)
                    carrierDragFatigue01 = Mathf.Max(0f, carrierDragFatigue01 - 0.12f * dt);
                lastDragDrainPerSec = 0f;
            }
            StepPlayerDrag();

            float now = Time.time;
            if (now >= nextCrawlTickAt)
            {
                nextCrawlTickAt = now + 0.10f;
                StepWoundedCrawlers(now);
            }
        }

        private void StepPlayerDrag()
        {
            if (!IsDragging) return;

            BattleDirector dir = BattleDirector.Instance;
            ArenaTarget player = dir != null && dir.Possessed != null ? dir.Possessed.Body : null;
            bool carrierAlive = player != null && player.DeadFor <= 0f && player.Body != null && player.Body.Chest != null;

            if (!carrierAlive || draggedTarget == null || draggedBody == null)
            {
                ReleaseDrag();
                return;
            }

            Transform playerTf = player.Body.Chest.transform;
            Vector3 anchor = playerTf.position - playerTf.forward * 0.85f + new Vector3(0f, -0.10f, 0f);
            Vector3 bodyPos = draggedBody.position;
            if (!IsFiniteVec(anchor) || !IsFiniteVec(bodyPos)) { ReleaseDrag(); return; }
            Vector3 toAnchor = anchor - bodyPos;
            float dist = toAnchor.magnitude;
            if (!IsFinite(dist)) { ReleaseDrag(); return; }

            Vector3 dirNorm = dist > 0.01f ? (toAnchor / dist) : Vector3.zero;
            float closingSpeed = Vector3.Dot(draggedBody.velocity, dirNorm);
            if (!IsFinite(closingSpeed)) closingSpeed = 0f;

            DragPullSpec spec = DragAndCrawlModel.EvaluateDragPull(dist, closingSpeed, 78f, carrierAlive, true);
            if (spec.ShouldRelease)
            {
                ReleaseDrag();
                return;
            }

            if (spec.ForceNewtons > 0.5f)
            {
                float pullScale = 1.0f;
                if (draggedTarget.Brain != null && TacticalCombatManager.Instance != null)
                {
                    SoldierTacticalState dState = TacticalCombatManager.Instance.GetState(draggedTarget.Brain);
                    if (dState != null)
                    {
                        float dragSpeed = draggedBody.velocity.magnitude;
                        if (!IsFinite(dragSpeed)) dragSpeed = 0f;
                        float rawRough = Mathf.Abs(draggedBody.velocity.y) * 0.35f + (dist > 1.4f ? 0.25f : 0.08f);
                        float dragRough = IsFinite(rawRough) ? Mathf.Clamp01(rawRough) : 0.08f;
                        if (!MedicalModel.IsTreatmentStableDuringCasevac(in dState.LastMedical, dragSpeed, dragRough))
                            pullScale = 0.82f;
                        if (DeepPhysiologyRuntime.Instance != null && DeepPhysiologyRuntime.Instance.TryGetState(draggedTarget, out HemodynamicsState dHemo, out _) && !DeepPhysiologyModel.IsHemodynamicallyStable(in dHemo))
                            pullScale = Mathf.Min(pullScale, 0.78f);
                    }
                }
                float carrierBloodLoss01 = 0f;
                if (DeepPhysiologyRuntime.Instance != null &&
                    DeepPhysiologyRuntime.Instance.TryGetPlayerState(out HemodynamicsState carrierHemo, out _))
                {
                    float rawLoss = (HemodynamicsState.NormalBloodMl - carrierHemo.BloodVolumeMl) / HemodynamicsState.NormalBloodMl;
                    carrierBloodLoss01 = (float.IsNaN(rawLoss) || float.IsInfinity(rawLoss)) ? 0f : Mathf.Clamp01(rawLoss);
                }
                bool hasAdrenaline = CombatStaminaSystem.Instance != null && CombatStaminaSystem.Instance.State.AdrenalineSec > 0f;
                float drainPerSec = CombatStaminaModel.ComputeDragStaminaDrainPerSec(78f, carrierBloodLoss01, hasAdrenaline);
                if (float.IsNaN(drainPerSec) || float.IsInfinity(drainPerSec) || drainPerSec < 0f) drainPerSec = 0f;
                lastDragDrainPerSec = drainPerSec;
                float dtDrag = Time.fixedDeltaTime;
                if (!float.IsNaN(dtDrag) && !float.IsInfinity(dtDrag) && dtDrag > 0f)
                {
                    carrierDragFatigue01 = Mathf.Clamp01(carrierDragFatigue01 + drainPerSec * dtDrag);
                }
                float staminaScale = Mathf.Lerp(1.0f, 0.72f, carrierDragFatigue01);
                if (CombatStaminaSystem.Instance != null && CombatStaminaSystem.Instance.State.IsExhausted)
                {
                    staminaScale *= 0.85f;
                }
                pullScale *= staminaScale;
                float forceMag = (spec.ForceNewtons + spec.DampingForce) * pullScale;
                if (IsFinite(pullScale) && IsFinite(forceMag))
                {
                    Vector3 pullVec = dirNorm * forceMag + new Vector3(0f, 140f * pullScale, 0f);
                    if (IsFiniteVec(pullVec)) { draggedBody.WakeUp(); draggedBody.AddForce(pullVec, ForceMode.Force); }
                }
            }
        }

        private void StepWoundedCrawlers(float now)
        {
            FrameTransformCache.RefreshIfNeeded();
            int count = FrameTransformCache.Count;
            if (count <= 0) return;

            int processed = 0;
            for (int i = 0; i < count && processed < MaxActiveCrawlers; i++)
            {
                ref readonly var s = ref FrameTransformCache.GetAt(i);
                if (!s.Alive || s.Target == null || s.Target.Body == null || s.CameraDistSq > 36f * 36f) continue;

                // Check if legs are broken/disabled via AnatomyStructuralSystem or TacticalCombatManager
                bool legsDisabled = false;
                float bloodLoss = 0f;
                var tcm = TacticalCombatManager.Instance;
                var state = (tcm != null && s.Brain != null) ? tcm.GetState(s.Brain) : null;
                if (state != null)
                {
                    legsDisabled = state.Anatomy.LegsParalyzed
                        || state.Anatomy.LeftLegOrKneeBroken
                        || state.Anatomy.RightLegOrKneeBroken;
                    float rawBloodLoss = state.Medical.BloodLostMl / MedicalModel.FatalBloodLossMl;
                    bloodLoss = IsFinite(rawBloodLoss) ? Mathf.Clamp01(rawBloodLoss) : 0f;
                    if (!MedicalModel.IsTreatmentStableDuringCasevac(in state.LastMedical, 0.35f, 0.25f))
                        bloodLoss = Mathf.Clamp01(bloodLoss + 0.08f);
                }
                if (!legsDisabled) continue;

                Rigidbody chestRb = s.Target.Body.Chest != null ? s.Target.Body.Chest.Body : null;
                if (chestRb == null || chestRb.isKinematic) continue;

                int tid = s.Target.GetInstanceID();
                if (lastSmearByTargetId.Count > 128)
                    lastSmearByTargetId.Clear();
                lastSmearByTargetId.TryGetValue(tid, out float lastSmearAt);

                CrawlStepSpec step = DragAndCrawlModel.EvaluateWoundedCrawl(
                    alive: true,
                    legsDisabled: true,
                    armsUsable: true,
                    bloodLoss01: bloodLoss,
                    phaseSeconds: now + (tid & 15) * 0.17f,
                    lastSmearAgoSec: now - lastSmearAt);

                if (!step.Active) continue;
                processed++;

                // Crawl away from nearest enemy (toward cover/safety)
                Vector3 crawlDir = -s.Target.Body.Chest.transform.forward;
                if (s.NearestEnemyCacheIdx >= 0 && s.NearestEnemyCacheIdx < count)
                {
                    ref readonly var enemy = ref FrameTransformCache.GetAt(s.NearestEnemyCacheIdx);
                    Vector3 away = s.Position - enemy.Position;
                    away.y = 0f;
                    if (away.sqrMagnitude > 0.25f) crawlDir = away.normalized;
                }
                crawlDir.y = 0f;
                if (crawlDir.sqrMagnitude < 0.01f) continue;
                crawlDir.Normalize();

                if (step.ForwardPullForce > 1f && IsFinite(step.ForwardPullForce) && IsFiniteVec(crawlDir))
                {
                    chestRb.AddForce(crawlDir * step.ForwardPullForce, ForceMode.Force);
                    if (IsFinite(step.LateralSwayTorque)) chestRb.AddTorque(Vector3.up * step.LateralSwayTorque, ForceMode.Force);
                }

                if (step.EmitBloodSmear && WallBloodDecalPool.Instance != null)
                {
                    lastSmearByTargetId[tid] = now;
                    Vector3 floorPos = s.Position;
                    if (Physics.Raycast(s.Position + Vector3.up * 0.45f, Vector3.down, out RaycastHit hit, 1.5f, ~((1 << 2) | (1 << 8))))
                    {
                        floorPos = hit.point;
                        WallBloodDecalPool.Instance.SpawnDirectSurfaceSplatter(
                            floorPos, hit.normal, crawlDir, arterial: false, heavy: false);
                    }
                }
            }
        }
    }
}

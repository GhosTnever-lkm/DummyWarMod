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
            ClearAll();
        }

        public void ClearAll()
        {
            draggedTarget = null;
            draggedBody = null;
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
            if (!IsDragging) return;
            draggedTarget = null;
            draggedBody = null;
            if (BattleDirector.Instance != null)
            {
                BattleDirector.Instance.Notice?.Invoke("Вы отпустили бойца");
            }
        }

        private void FixedUpdate()
        {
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
            Vector3 toAnchor = anchor - bodyPos;
            float dist = toAnchor.magnitude;

            Vector3 dirNorm = dist > 0.01f ? (toAnchor / dist) : Vector3.zero;
            float closingSpeed = Vector3.Dot(draggedBody.velocity, dirNorm);

            DragPullSpec spec = DragAndCrawlModel.EvaluateDragPull(dist, closingSpeed, 78f, carrierAlive, true);
            if (spec.ShouldRelease)
            {
                ReleaseDrag();
                return;
            }

            if (spec.ForceNewtons > 0.5f)
            {
                // Slight upward lift so shoulders don't snag on floor edges
                Vector3 pullVec = dirNorm * (spec.ForceNewtons + spec.DampingForce) + new Vector3(0f, 140f, 0f);
                draggedBody.WakeUp();
                draggedBody.AddForce(pullVec, ForceMode.Force);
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
                var state = tcm != null ? tcm.GetState(s.Brain) : null;
                if (state != null)
                {
                    legsDisabled = state.Anatomy.LegsParalyzed
                        || state.Anatomy.LeftLegOrKneeBroken
                        || state.Anatomy.RightLegOrKneeBroken;
                    bloodLoss = Mathf.Clamp01(state.Medical.BloodLostMl / MedicalModel.FatalBloodLossMl);
                }
                if (!legsDisabled) continue;

                Rigidbody chestRb = s.Target.Body.Chest != null ? s.Target.Body.Chest.Body : null;
                if (chestRb == null || chestRb.isKinematic) continue;

                int tid = s.Target.GetInstanceID();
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

                if (step.ForwardPullForce > 1f)
                {
                    chestRb.AddForce(crawlDir * step.ForwardPullForce, ForceMode.Force);
                    chestRb.AddTorque(Vector3.up * step.LateralSwayTorque, ForceMode.Force);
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

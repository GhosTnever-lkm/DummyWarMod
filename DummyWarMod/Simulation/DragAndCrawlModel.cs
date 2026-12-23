using System;

namespace DummyWarMod.Simulation
{
    public struct DragPullSpec
    {
        public bool ShouldRelease;
        public float ForceNewtons;
        public float DampingForce;
        public float PlayerSpeedMultiplier;
    }

    public struct CrawlStepSpec
    {
        public bool Active;
        public float ForwardPullForce;
        public float LateralSwayTorque;
        public bool EmitBloodSmear;
    }

    public struct CasevacDragDecision
    {
        public bool ShouldDrag;
        public string Reason;
    }

    /// <summary>
    /// Pure simulation math for physical body/wounded dragging (Hold Y -> Drag)
    /// and rhythmic arm-pull wounded crawling with smeared blood trails.
    /// </summary>
    public static class DragAndCrawlModel
    {
        public const float MaxTetherMeters = 3.25f;
        public const float IdealDragDistanceM = 1.10f;
        public const float MinDragCommitSec = 2.0f;
        public const float MinReleaseCooldownSec = 3.5f;

        public static DragPullSpec EvaluateDragPull(
            float currentDistMeters,
            float closingSpeedMps,
            float targetMassKg,
            bool carrierAlive,
            bool targetValid)
        {
            if (!carrierAlive || !targetValid
                || float.IsNaN(currentDistMeters) || float.IsInfinity(currentDistMeters)
                || currentDistMeters < 0f || currentDistMeters > MaxTetherMeters)
            {
                return new DragPullSpec { ShouldRelease = true, PlayerSpeedMultiplier = 1f };
            }

            float safeClosing = (float.IsNaN(closingSpeedMps) || float.IsInfinity(closingSpeedMps)) ? 0f : closingSpeedMps;
            float rawMass = (float.IsNaN(targetMassKg) || float.IsInfinity(targetMassKg) || targetMassKg <= 1f) ? 78f : targetMassKg;
            float mass = SimMath.Clamp(rawMass, 35f, 130f);
            float stretch = Math.Max(0f, currentDistMeters - IdealDragDistanceM);
            float springK = mass * 16.5f;
            float force = SimMath.Clamp(stretch * springK, 0f, mass * 28f);
            float damp = SimMath.Clamp(-safeClosing * mass * 3.8f, -mass * 12f, mass * 12f);

            // Heavier bodies slow carrier naturally (0.56..0.72x speed)
            float speedMult = SimMath.Clamp(0.76f - (mass - 50f) * 0.0025f, 0.52f, 0.74f);

            return new DragPullSpec
            {
                ShouldRelease = false,
                ForceNewtons = force,
                DampingForce = damp,
                PlayerSpeedMultiplier = speedMult
            };
        }

        /// <summary>
        /// Hysteresis gate for AI CASEVAC dragging to prevent rapid grab/release "drag carousels".
        /// Enforces a minimum post-release cooldown and minimum hold commitment unless safe cover is reached,
        /// the carrier is pinned by heavy fire, or stamina is critically depleted.
        /// </summary>
        public static CasevacDragDecision EvaluateCasevacDragCommitment(
            bool currentlyDragging,
            float dragElapsedSec,
            float timeSinceLastReleaseSec,
            bool casualtyInSafeCover,
            bool carrierUnderHeavyFire,
            float carrierStamina01)
        {
            float elapsed = (float.IsNaN(dragElapsedSec) || float.IsInfinity(dragElapsedSec) || dragElapsedSec < 0f) ? 0f : dragElapsedSec;
            float sinceRelease = (float.IsNaN(timeSinceLastReleaseSec) || float.IsInfinity(timeSinceLastReleaseSec) || timeSinceLastReleaseSec < 0f) ? 0f : timeSinceLastReleaseSec;
            float stamina = (float.IsNaN(carrierStamina01) || float.IsInfinity(carrierStamina01)) ? 1f : SimMath.Clamp01(carrierStamina01);

            if (casualtyInSafeCover)
                return new CasevacDragDecision { ShouldDrag = false, Reason = "casualty_in_safe_cover" };

            if (currentlyDragging)
            {
                if (stamina < 0.12f)
                    return new CasevacDragDecision { ShouldDrag = false, Reason = "carrier_exhausted" };
                if (carrierUnderHeavyFire && elapsed >= MinDragCommitSec)
                    return new CasevacDragDecision { ShouldDrag = false, Reason = "carrier_under_heavy_fire" };
                return new CasevacDragDecision { ShouldDrag = true, Reason = elapsed < MinDragCommitSec ? "commit_hold" : "continue_evac" };
            }

            if (sinceRelease < MinReleaseCooldownSec)
                return new CasevacDragDecision { ShouldDrag = false, Reason = "release_cooldown" };
            if (carrierUnderHeavyFire)
                return new CasevacDragDecision { ShouldDrag = false, Reason = "blocked_by_heavy_fire" };
            if (stamina < 0.25f)
                return new CasevacDragDecision { ShouldDrag = false, Reason = "insufficient_stamina" };

            return new CasevacDragDecision { ShouldDrag = true, Reason = "start_evac" };
        }

        public static CrawlStepSpec EvaluateWoundedCrawl(
            bool alive,
            bool legsDisabled,
            bool armsUsable,
            float bloodLoss01,
            float phaseSeconds,
            float lastSmearAgoSec)
        {
            if (float.IsNaN(bloodLoss01) || float.IsInfinity(bloodLoss01)) bloodLoss01 = 0f;
            if (float.IsNaN(phaseSeconds) || float.IsInfinity(phaseSeconds)) phaseSeconds = 0f;
            if (float.IsNaN(lastSmearAgoSec) || float.IsInfinity(lastSmearAgoSec)) lastSmearAgoSec = 0f;
            bloodLoss01 = SimMath.Sanitize(bloodLoss01); phaseSeconds = SimMath.Sanitize(phaseSeconds); lastSmearAgoSec = SimMath.Sanitize(lastSmearAgoSec);
            if (!alive || !legsDisabled || !armsUsable || bloodLoss01 >= 0.88f)
            {
                return default;
            }

            // Exhaustion slows arm-pull cadence from 0.85 Hz down to 0.42 Hz
            float stamina = SimMath.Clamp(1f - bloodLoss01 * 0.75f, 0.25f, 1f);
            float freqHz = 0.42f + 0.43f * stamina;
            float cycle = (phaseSeconds * freqHz) % 1f;
            if (cycle < 0f) cycle += 1f;

            // Pull stroke happens during [0.0..0.48], recovery reach during [0.48..1.0]
            float stroke = cycle < 0.48f ? (float)Math.Sin((cycle / 0.48f) * Math.PI) : 0f;
            float pullForce = stroke * (165f + 135f * stamina);
            float swaySign = ((int)(phaseSeconds * freqHz) & 1) == 0 ? 1f : -1f;
            float swayTorque = stroke * swaySign * 14f;

            bool emitSmear = stroke > 0.55f && lastSmearAgoSec >= 0.65f;

            return new CrawlStepSpec
            {
                Active = true,
                ForwardPullForce = pullForce,
                LateralSwayTorque = swayTorque,
                EmitBloodSmear = emitSmear
            };
        }
    }
}

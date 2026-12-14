using System;

namespace DummyWarMod.Simulation
{
    public struct NeckWoundSnapshot
    {
        public bool Active;
        public bool ClutchingNeck;      // Both hands desperately gripping throat
        public bool CollapsedToKnees;   // Drops to knees as blood pressure falls
        public float PulseIntensity01;  // Systolic arterial spurt wave (0..1)
        public float Pressure01;        // Effective arterial jet pressure (0..1)
        public float BleedMlPerSec;     // Active arterial loss rate
        public float AgeSec;
    }

    /// <summary>
    /// Pure simulation model for realistic neck / carotid artery wounds:
    /// - Detects hits to the throat/neck zone (lower Head or upper Chest / Neck capsule)
    /// - Drives desperate two-handed throat clutching, kneeling collapse, and heart-synchronized
    ///   arterial blood spurting that weakens with blood pressure loss.
    /// </summary>
    public sealed class NeckWoundModel
    {
        public bool Active { get; private set; }
        public float AgeSec { get; private set; }
        public float Severity { get; private set; }
        public bool Bandaged { get; private set; }
        private float deadAgeSec;

        /// <summary>
        /// Geometric check matching DummyWar RagdollBody proportions:
        /// - Chest center is y=1.265, top=1.45, Neck capsule child sits at local y=+0.22 (0.13..0.31)
        /// - Head center is y=1.675, brain kill cutoff is local y > -0.035; local y <= -0.042 is jaw/throat/neck!
        /// </summary>
        public static bool IsNeckHit(bool isHeadZone, float headLocalY, bool isChestZone, float chestLocalY)
        {
            if (float.IsNaN(headLocalY) || float.IsInfinity(headLocalY)) headLocalY = 0f;
            if (float.IsNaN(chestLocalY) || float.IsInfinity(chestLocalY)) chestLocalY = 0f;
            headLocalY = SimMath.Sanitize(headLocalY); chestLocalY = SimMath.Sanitize(chestLocalY);
            if (isHeadZone && headLocalY <= -0.042f)
                return true;
            if (isChestZone && chestLocalY >= 0.130f)
                return true;
            return false;
        }

        public void Inflict(float energy)
        {
            float safeEnergy = (float.IsNaN(energy) || float.IsInfinity(energy) || energy < 0f) ? 1.0f : energy;
            Active = true;
            Bandaged = false;
            deadAgeSec = 0f;
            Severity = SimMath.Clamp(Severity + SimMath.Clamp(0.65f + safeEnergy * 0.35f, 0.65f, 1.6f), 0.65f, 2.0f);
            if (AgeSec > 10f) AgeSec = 0f;
        }

        public void Stabilize()
        {
            Bandaged = true;
            Active = false;
            Severity = 0f;
            AgeSec = 0f;
            deadAgeSec = 0f;
        }

        public void Reset()
        {
            Active = false;
            Bandaged = false;
            Severity = 0f;
            AgeSec = 0f;
            deadAgeSec = 0f;
        }

        public NeckWoundSnapshot Step(float dt, float heartPhase, float bloodPressure01, float consciousness01, bool isDead)
        {
            dt = SimMath.SafeDt(dt); heartPhase = SimMath.Sanitize(heartPhase); bloodPressure01 = SimMath.Sanitize(bloodPressure01); consciousness01 = SimMath.Sanitize(consciousness01);
            if (!Active || Bandaged)
            {
                return default;
            }

            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f) dt = 0f;
            if (dt > 0f)
            {
                AgeSec += dt;
                if (isDead) deadAgeSec += dt;
            }

            float safeBp = (float.IsNaN(bloodPressure01) || float.IsInfinity(bloodPressure01)) ? 0.5f : bloodPressure01;
            float safeCons = (float.IsNaN(consciousness01) || float.IsInfinity(consciousness01)) ? 0f : consciousness01;
            float safePhase = (float.IsNaN(heartPhase) || float.IsInfinity(heartPhase)) ? 0f : heartPhase;

            float pressure = SimMath.Clamp01(safeBp);
            if (isDead)
            {
                // Post-mortem pressure falls off smoothly over ~8 seconds from time of death
                pressure *= (float)Math.Exp(-Math.Max(0f, deadAgeSec - 1f) * 0.25f);
            }

            // Sharp systolic heartbeat wave: sin^4(2*pi*heartPhase)
            double s = Math.Sin(safePhase * Math.PI * 2.0);
            float pulse = s > 0.0 ? (float)(s * s * s * s) : 0f;
            if (isDead) pulse = 0f;

            bool conscious = !isDead && safeCons >= 0.20f;
            bool clutching = conscious;
            bool kneel = conscious && (AgeSec >= 1.35f || pressure < 0.72f || safeCons < 0.65f);

            // Pressing hands to neck reduces bleeding by ~28%, but arterial pressure still spurts between fingers
            float compressionMult = clutching ? 0.72f : 1.0f;
            float bleedRate = (isDead ? 6f : (52f * Severity * (0.35f + 1.45f * pulse))) * pressure * compressionMult;

            return new NeckWoundSnapshot
            {
                Active = true,
                ClutchingNeck = clutching,
                CollapsedToKnees = kneel,
                PulseIntensity01 = pulse * pressure,
                Pressure01 = pressure,
                BleedMlPerSec = bleedRate,
                AgeSec = AgeSec
            };
        }
    }
}

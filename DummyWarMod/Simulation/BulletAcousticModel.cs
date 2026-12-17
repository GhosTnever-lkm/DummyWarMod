using System;

namespace DummyWarMod.Simulation
{
    public enum BulletPassKind : byte
    {
        None = 0,
        SubsonicWhiz = 1,
        SupersonicCrack = 2
    }

    public enum BulletCaliberAudioClass : byte
    {
        PistolSubsonic = 0,
        Rifle556 = 1,
        Rifle762 = 2,
        Magnum338 = 3,
        AntiMateriel50 = 4
    }

    public struct BulletAcousticResult
    {
        public BulletPassKind Kind;
        public BulletCaliberAudioClass CaliberClass;
        public bool IsNearEarSnap;    // Razor-sharp crack <= 1.85m from ear
        public float ClosestDistanceM;
        public float Volume01;
        public float Pitch;
        public float StereoPan;       // -1 (left) .. +1 (right)
        public float CameraFlinchDeg; // tiny 0..0.22 deg shock jolt on very close high-caliber pass
        public SimVec3 ClosestPoint;
    }

    /// <summary>
    /// Pure ballistic acoustics model for supersonic N-wave bullet cracks (&gt;340 m/s),
    /// subsonic whizzes (120..335 m/s), and metallic/concrete ricochet zings.
    /// Zero Unity dependencies for deterministic unit testing.
    /// </summary>
    public static class BulletAcousticModel
    {
        public const float SpeedOfSoundMps = 340.0f;
        public const float MaxCrackRadiusM = 5.6f;
        public const float MaxWhizRadiusM = 3.4f;
        public const float NearEarSnapRadiusM = 1.85f;

        /// <summary>
        /// Classifies bullet ballistic pass-by into distinct caliber acoustic banks (5.56 / 7.62 / .338 / .50 BMG / Subsonic pistol).
        /// </summary>
        public static BulletCaliberAudioClass ClassifyCaliber(float bulletMassKg, float bulletSpeedMps)
        {
            float m = SimMath.Sanitize(bulletMassKg);
            float v = SimMath.Sanitize(bulletSpeedMps);
            if (v < SpeedOfSoundMps) return BulletCaliberAudioClass.PistolSubsonic;
            if (m >= 0.028f) return BulletCaliberAudioClass.AntiMateriel50; // .50 BMG (~42-46g)
            if (m >= 0.0135f) return BulletCaliberAudioClass.Magnum338;     // .338 Lapua (~16.2g)
            if (m >= 0.0068f) return BulletCaliberAudioClass.Rifle762;      // 7.62x39 / 7.62x51 / 7.62x54R
            return BulletCaliberAudioClass.Rifle556;                         // 5.45 / 5.56 / 4.6 / 5.7
        }

        public static BulletAcousticResult EvaluateFlyby(
            SimVec3 segStart,
            SimVec3 segEnd,
            SimVec3 listenerPos,
            SimVec3 listenerRight,
            float bulletSpeedMps,
            float bulletMassKg)
        {
            bulletSpeedMps = SimMath.Sanitize(bulletSpeedMps); bulletMassKg = SimMath.Sanitize(bulletMassKg);
            var none = new BulletAcousticResult { Kind = BulletPassKind.None, ClosestDistanceM = 999f };
            if (float.IsNaN(bulletSpeedMps) || bulletSpeedMps < 110f) return none;

            SimVec3 ab = segEnd - segStart;
            float abLenSq = ab.SqrMagnitude;
            if (abLenSq < 1e-6f) return none;

            SimVec3 ap = listenerPos - segStart;
            float t = SimVec3.Dot(ap, ab) / abLenSq;
            // Only trigger when the closest approach actually happens inside this flight segment
            // (prevents duplicate cracks on consecutive segments of the same bullet!)
            if (t <= 0.0f || t >= 1.0f) return none;

            SimVec3 closest = segStart + ab * t;
            SimVec3 delta = closest - listenerPos;
            float dist = delta.Magnitude;

            bool supersonic = bulletSpeedMps >= SpeedOfSoundMps;
            float maxRadius = supersonic ? MaxCrackRadiusM : MaxWhizRadiusM;
            if (dist > maxRadius) return none;

            float prox = SimMath.Clamp(1f - (dist / maxRadius), 0f, 1f);
            float massFactor = SimMath.Clamp((bulletMassKg > 0f ? bulletMassKg : 0.008f) / 0.010f, 0.55f, 2.2f);
            float mach = bulletSpeedMps / SpeedOfSoundMps;

            float vol = supersonic
                ? SimMath.Clamp((0.28f + 0.72f * prox * prox) * SimMath.Clamp(0.85f + (mach - 1f) * 0.25f, 0.85f, 1.25f), 0.12f, 1.0f)
                : SimMath.Clamp(0.22f + 0.58f * prox * prox, 0.10f, 0.80f);

            float pitch = supersonic
                ? SimMath.Clamp(1.08f - (massFactor - 0.8f) * 0.18f + prox * 0.12f, 0.72f, 1.32f)
                : SimMath.Clamp(0.95f + prox * 0.18f - (massFactor - 0.8f) * 0.12f, 0.72f, 1.25f);

            float pan = 0f;
            if (dist > 0.05f)
            {
                SimVec3 dirToSound = delta * (1f / dist);
                pan = SimMath.Clamp(SimVec3.Dot(dirToSound, listenerRight), -0.95f, 0.95f);
            }

            float flinch = (supersonic && dist < 1.9f)
                ? SimMath.Clamp((1f - dist / 1.9f) * 0.14f * SimMath.Clamp(massFactor, 0.7f, 1.8f), 0f, 0.24f)
                : 0f;

            BulletCaliberAudioClass calClass = ClassifyCaliber(bulletMassKg, bulletSpeedMps);
            bool nearSnap = supersonic && dist <= NearEarSnapRadiusM;

            return new BulletAcousticResult
            {
                Kind = supersonic ? BulletPassKind.SupersonicCrack : BulletPassKind.SubsonicWhiz,
                CaliberClass = calClass,
                IsNearEarSnap = nearSnap,
                ClosestDistanceM = dist,
                Volume01 = vol,
                Pitch = pitch,
                StereoPan = pan,
                CameraFlinchDeg = flinch,
                ClosestPoint = closest
            };
        }

        public static float EvaluateRicochetVolume(float distanceToListenerM, float exitSpeedMps, bool isMetal)
        {
            distanceToListenerM = SimMath.Sanitize(distanceToListenerM); exitSpeedMps = SimMath.Sanitize(exitSpeedMps);
            if (distanceToListenerM < 0f || distanceToListenerM > 32f || exitSpeedMps < 60f) return 0f;
            float att = SimMath.Clamp(1f - (distanceToListenerM / 32f), 0f, 1f);
            float baseGain = isMetal ? 0.88f : 0.62f;
            return SimMath.Clamp(baseGain * att * att, 0.05f, 0.95f);
        }
    }
}

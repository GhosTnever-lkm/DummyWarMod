using System;

namespace DummyWarMod.Simulation
{
    public struct TinnitusState
    {
        public float Intensity01;
        public float VolumeDucking01;
    }

    public struct ShockVignetteState
    {
        public float DarkEdgeAlpha;
        public float RedPulseAlpha;
        public float HeartbeatBpm;
    }

    public struct VehicleRecoilImpulse
    {
        public float PitchKickDeg;
        public float RollKickDeg;
    }

    public enum RadioSitrepPriority { Low = 0, Normal = 1, Tactical = 2, Urgent = 3, Critical = 4 }

    public struct RadioSitrepDecision
    {
        public bool ShouldEmit;
        public RadioSitrepPriority EffectivePriority;
        public float MinTopicCooldownSec;
        public float MinAnyCooldownSec;
    }

    /// <summary>
    /// Pure-logic model for Pillar D (#31-#40):
    /// Tinnitus & Muffled Hearing, Dynamic Heartbeat, ATLS Shock Vignette,
    /// Directional Threat Arcs, Screen Rain/Blood Droplets, Tank Thermal/NVG,
    /// Vehicle Smoke Launchers "Tucha", Vehicle Field Repair, Vehicle Recoil, Radio Sitrep Feed.
    /// </summary>
    public static class CombatImmersionModel
    {
        public const int VehicleSmokeMaxSalvos = 2;
        public const float VehicleRepairHpFraction = 0.25f;

        public static TinnitusState TriggerBlastTinnitus(float currentIntensity01, float blastDistanceMeters, float blastPower)
        {
            if (float.IsNaN(currentIntensity01) || float.IsInfinity(currentIntensity01)) currentIntensity01 = 0f;
            if (float.IsNaN(blastDistanceMeters) || float.IsInfinity(blastDistanceMeters)) blastDistanceMeters = 0f;
            if (float.IsNaN(blastPower) || float.IsInfinity(blastPower)) blastPower = 0f;
            currentIntensity01 = SimMath.Sanitize(currentIntensity01); blastDistanceMeters = SimMath.Sanitize(blastDistanceMeters); blastPower = SimMath.Sanitize(blastPower);
            if (blastDistanceMeters > 18f)
                return new TinnitusState { Intensity01 = currentIntensity01, VolumeDucking01 = currentIntensity01 * 0.62f };

            float prox = 1f - SimMath.Clamp(blastDistanceMeters / 18f, 0f, 1f);
            float add = prox * prox * SimMath.Clamp(blastPower / 6f, 0.35f, 1.35f);
            float next = SimMath.Clamp(Math.Max(currentIntensity01, add), 0f, 1f);
            return new TinnitusState
            {
                Intensity01 = next,
                VolumeDucking01 = next * 0.62f
            };
        }

        public static TinnitusState DecayTinnitus(float currentIntensity01, float dt)
        {
            currentIntensity01 = SimMath.Sanitize(currentIntensity01); dt = SimMath.SafeDt(dt);
            float next = Math.Max(0f, currentIntensity01 - 0.16f * SimMath.Clamp(dt, 0f, 1f));
            return new TinnitusState { Intensity01 = next, VolumeDucking01 = next * 0.62f };
        }

        public static ShockVignetteState ComputeShockVignette(int atlsShockStage, float heartRateBpm, float timeSec)
        {
            heartRateBpm = SimMath.Sanitize(heartRateBpm); timeSec = SimMath.Sanitize(timeSec);
            float hr = SimMath.Clamp(heartRateBpm, 40f, 185f);
            if (atlsShockStage <= 0)
                return new ShockVignetteState { DarkEdgeAlpha = 0f, RedPulseAlpha = 0f, HeartbeatBpm = hr };

            float baseDark = atlsShockStage == 1 ? 0.14f : (atlsShockStage == 2 ? 0.32f : (atlsShockStage == 3 ? 0.52f : 0.72f));
            float pulseFreq = hr / 60f;
            float pulse = 0.5f + 0.5f * (float)Math.Sin(timeSec * pulseFreq * Math.PI * 2.0);
            float redAlpha = (atlsShockStage >= 2 ? 0.12f * atlsShockStage : 0.05f) * (0.45f + 0.55f * pulse);

            return new ShockVignetteState
            {
                DarkEdgeAlpha = baseDark,
                RedPulseAlpha = SimMath.Clamp(redAlpha, 0f, 0.55f),
                HeartbeatBpm = hr
            };
        }

        public static float ComputeRelativeThreatAngleDeg(float viewerYawDeg, float dx, float dz)
        {
            if (float.IsNaN(viewerYawDeg) || float.IsInfinity(viewerYawDeg)) viewerYawDeg = 0f;
            if (float.IsNaN(dx) || float.IsInfinity(dx)) dx = 0f;
            if (float.IsNaN(dz) || float.IsInfinity(dz)) dz = 0f;
            viewerYawDeg = SimMath.Sanitize(viewerYawDeg); dx = SimMath.Sanitize(dx); dz = SimMath.Sanitize(dz);
            float worldAz = (float)(Math.Atan2(dx, dz) * (180.0 / Math.PI));
            return TacticalEquipmentModel.NormalizeAngleDeg(worldAz - viewerYawDeg);
        }

        public static VehicleRecoilImpulse ComputeVehicleGunRecoil(float gunCaliberMm, float turretRelativeYawDeg)
        {
            gunCaliberMm = SimMath.Sanitize(gunCaliberMm); turretRelativeYawDeg = SimMath.Sanitize(turretRelativeYawDeg);
            float mag = SimMath.Clamp(gunCaliberMm / 125f, 0.12f, 1.2f) * 3.8f;
            double rad = turretRelativeYawDeg * (Math.PI / 180.0);
            return new VehicleRecoilImpulse
            {
                PitchKickDeg = -(float)Math.Cos(rad) * mag,
                RollKickDeg = (float)Math.Sin(rad) * mag * 0.85f
            };
        }

        public static float ApplyVehicleFieldRepair(float currentHp, float maxHp)
        {
            if (float.IsNaN(currentHp) || float.IsInfinity(currentHp)) currentHp = 0f;
            if (float.IsNaN(maxHp) || float.IsInfinity(maxHp)) maxHp = 0f;
            currentHp = SimMath.Sanitize(currentHp); maxHp = SimMath.Sanitize(maxHp);
            if (maxHp <= 0f || currentHp <= 0f) return currentHp;
            return Math.Min(maxHp, currentHp + maxHp * VehicleRepairHpFraction);
        }

        public static bool CanFireVehicleSmokeSalvo(ref int salvosRemaining)
        {
            if (salvosRemaining <= 0) return false;
            salvosRemaining--;
            return true;
        }

        /// <summary>
        /// Priority &amp; anti-spam gate for tactical radio sitrep callouts under suppression
        /// or active POW escort (prevents overlapping chatter while letting urgent alerts through).
        /// </summary>
        public static bool ShouldEmitRadioCallout(
            float nowSec,
            float lastEmitSec,
            bool isUrgent,
            bool underHeavySuppression,
            bool escortingPow)
        {
            if (float.IsNaN(nowSec) || float.IsInfinity(nowSec)
                || float.IsNaN(lastEmitSec) || float.IsInfinity(lastEmitSec))
                return false;

            float elapsed = nowSec - lastEmitSec;
            if (elapsed < 0f) return false;

            float minCooldown = isUrgent ? 1.8f : (underHeavySuppression ? 5.2f : (escortingPow ? 4.0f : 3.4f));
            return elapsed >= minCooldown;
        }

        /// <summary>
        /// Returns an effective radio priority score [0..100] prioritizing urgent threats,
        /// heavy suppression alerts, and active POW escort coordination.
        /// </summary>
        public static int ComputeTacticalRadioPriority(
            bool isUrgent,
            bool underHeavySuppression,
            bool escortingPow,
            int basePriority)
        {
            int p = Math.Max(0, Math.Min(100, basePriority));
            if (isUrgent) p += 20;
            if (underHeavySuppression) p += 10;
            if (escortingPow) p += 8;
            return Math.Min(100, p);
        }
    }
}
